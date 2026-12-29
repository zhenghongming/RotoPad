using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;

namespace RotoPad.App.Services;

/// <summary>GitHub 上最新 Release 的信息（用于更新提示与一键更新）。</summary>
public sealed class UpdateInfo
{
    public string Version { get; init; } = string.Empty;
    public string TagName { get; init; } = string.Empty;
    public string ReleaseName { get; init; } = string.Empty;
    public string ReleaseNotes { get; init; } = string.Empty;
    public string ReleaseUrl { get; init; } = string.Empty;
    public string? AssetName { get; init; }
    public string? AssetDownloadUrl { get; init; }
    public long AssetSize { get; init; }
    public string? ChecksumDownloadUrl { get; init; }
   /// <summary>GitHub API 资产自带的 SHA256 digest（形如 sha256:&lt;hex&gt;），存在时优先用于完整性校验。</summary>
    public string? AssetSha256Digest { get; init; }
   /// <summary>发布资产提供了 digest 字段，但格式无法识别/不是 sha256 十六进制。</summary>
    public bool AssetDigestInvalid { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    public string DisplayVersion => string.IsNullOrWhiteSpace(Version) ? TagName : Version;
}

/// <summary>一次检查更新的结果：IsUpdateAvailable=false 表示当前已是最新版本。</summary>
public sealed class UpdateCheckResult
{
    public bool IsUpdateAvailable { get; init; }
    public string CurrentVersion { get; init; } = string.Empty;
    public UpdateInfo Info { get; init; } = new();
}

/// <summary>
/// 检查 / 下载 / 应用更新。
/// 更新来源固定为 GitHub Releases（仓储 zhenghongming/RotoPad）；公开仓库无需 Token。
/// 一键更新流程：下载 zip → 校验 SHA256（有资产 digest 或 SHA256 文件时必须校验通过，缺失则不跳过声明）→ 启动临时 PowerShell 辅助进程 →
/// 调用方在启动辅助进程前显式确认未保存编辑器并让用户处理 → 主程序退出 → 辅助进程按 PID+启动时间确认旧进程退出后备份并覆盖（保留 Data / Logs）、失败回滚并清理新增文件后重启。
/// </summary>
public static class UpdateService
{
    public const string RepositoryUrl = "https://github.com/zhenghongming/RotoPad";
    private const string LatestReleaseApi = "https://api.github.com/repos/zhenghongming/RotoPad/releases/latest";
    private const string UserAgent = "RotoPad-UpdateChecker";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(8)
        })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>检查 GitHub 最新正式版是否新于当前版本；网络 / 接口错误抛出带中文说明的 UpdateException。</summary>
    public static async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken ct = default)
    {
        string json;
        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApi, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                int code = (int)resp.StatusCode;
                if (code == 403 && resp.Headers.TryGetValues("X-RateLimit-Remaining", out var vals)
                    && string.Equals(vals.FirstOrDefault(), "0", StringComparison.Ordinal))
                {
                    throw new UpdateException("GitHub 接口请求过于频繁（已触发匿名限流），请稍后再试。");
                }
                throw new UpdateException($"GitHub 返回错误状态 {code}，无法检查更新。");
            }
            json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (UpdateException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UpdateException("检查更新超时，请检查网络连接后重试。");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Warn($"检查更新失败：{ex.Message}");
            throw new UpdateException("无法连接 GitHub 检查更新，请检查网络后重试。");
        }

        ReleaseDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ReleaseDto>(json);
        }
        catch (JsonException ex)
        {
            Logger.Warn($"解析 GitHub Release 失败：{ex.Message}");
            throw new UpdateException("更新信息解析失败，请稍后重试。");
        }

        if (dto is null || string.IsNullOrWhiteSpace(dto.TagName))
        {
            throw new UpdateException("GitHub 上暂无可用 Release。");
        }
        if (dto.Prerelease || dto.Draft)
        {
            throw new UpdateException("最新 Release 为预发布版本，已跳过。");
        }

        var assets = dto.Assets ?? new List<AssetDto>();
        AssetDto? zip = PickZipAsset(assets);
        string zipBase = zip?.Name is not null ? Path.GetFileNameWithoutExtension(zip.Name) : string.Empty;
        // 优先选与 zip 同名（或同基础名）的 .sha256 文件，其次含 sha256 的文本清单（避免误选 .zip/.exe）
        AssetDto? checksum = assets.FirstOrDefault(a => zip?.Name is not null && a.Name is not null
                                 && string.Equals(a.Name, zip.Name + ".sha256", StringComparison.OrdinalIgnoreCase)
                                 && a.BrowserDownloadUrl is not null)
             ?? assets.FirstOrDefault(a => zipBase.Length > 0 && a.Name is not null
                                 && a.Name.Contains(zipBase, StringComparison.OrdinalIgnoreCase)
                                 && a.Name.Contains("sha256", StringComparison.OrdinalIgnoreCase)
                                 && a.BrowserDownloadUrl is not null)
             ?? assets.FirstOrDefault(a => a.Name is not null
                                 && a.Name.Contains("sha256", StringComparison.OrdinalIgnoreCase)
                                 && !a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                 && !a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                 && a.BrowserDownloadUrl is not null);

        string? rawDigest = zip?.Digest;
        string? digest = null;
        bool digestInvalid = false;
        if (!string.IsNullOrWhiteSpace(rawDigest))
        {
            string d = rawDigest!.Trim();
            if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                d = d[7..].Trim();
                if (Sha256ChecksumParser.IsValidHex64(d)) digest = d;
                else digestInvalid = true;
            }
            else
            {
                digestInvalid = true;
            }
        }

        string version = UpdateVersion.Normalize(dto.TagName);
        var info = new UpdateInfo
        {
            Version = version,
            TagName = dto.TagName,
            ReleaseName = dto.Name ?? dto.TagName,
            ReleaseNotes = CleanReleaseNotes(dto.Body),
            ReleaseUrl = string.IsNullOrWhiteSpace(dto.HtmlUrl) ? RepositoryUrl + "/releases/latest" : dto.HtmlUrl!,
            AssetName = zip?.Name,
            AssetDownloadUrl = zip?.BrowserDownloadUrl,
            AssetSize = zip?.Size ?? 0,
            ChecksumDownloadUrl = checksum?.BrowserDownloadUrl,
            AssetSha256Digest = digest,
            AssetDigestInvalid = digestInvalid,
            PublishedAt = dto.PublishedAt
        };

        bool newer = UpdateVersion.IsNewer(currentVersion, version);
        return new UpdateCheckResult
        {
            IsUpdateAvailable = newer,
            CurrentVersion = currentVersion,
            Info = info
        };
    }

    /// <summary>把 Release 说明里的 Markdown 标题 / 加粗 / 行内代码符号去掉，便于纯文本展示。</summary>
    private static string CleanReleaseNotes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string[] lines = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var sb = new StringBuilder();
        bool lastBlank = false;
        foreach (string rawLine in lines)
        {
            string line = rawLine.TrimEnd();
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                line = trimmed.TrimStart('#').TrimStart();
            }
            line = line.Replace("**", string.Empty).Replace("`", string.Empty);
            bool blank = line.Trim().Length == 0;
            if (blank && lastBlank) continue;
            sb.AppendLine(line);
            lastBlank = blank;
        }
        return sb.ToString().Trim();
    }

    private static AssetDto? PickZipAsset(List<AssetDto> assets)
    {
        var zips = assets.Where(a => !string.IsNullOrWhiteSpace(a.Name)
                                     && a.Name!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                     && !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl)).ToList();
        if (zips.Count == 0) return null;

        // 优先选名称含 RotoPad 且含 win/x64 的压缩包，其次任一带 win 的，最后回退第一个 zip
        return zips.FirstOrDefault(a => a.Name!.Contains("rotopad", StringComparison.OrdinalIgnoreCase)
                                        && (a.Name!.Contains("win", StringComparison.OrdinalIgnoreCase)
                                            || a.Name!.Contains("x64", StringComparison.OrdinalIgnoreCase)))
               ?? zips.FirstOrDefault(a => a.Name!.Contains("win", StringComparison.OrdinalIgnoreCase))
               ?? zips[0];
    }

    /// <summary>检查当前程序目录是否可写（一键更新覆盖文件前调用）；不可写时说明原因。</summary>
    public static void EnsureCanSelfUpdate()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            throw new UpdateException("无法定位当前程序文件，请前往 GitHub 手动下载更新包。");
        }

        string? dir = Path.GetDirectoryName(exe);
        if (string.IsNullOrWhiteSpace(dir))
        {
            throw new UpdateException("无法定位当前程序目录，请前往 GitHub 手动下载更新包。");
        }

        try
        {
            string probe = Path.Combine(dir, ".rotopad-update-probe-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
        }
        catch (Exception ex)
        {
            Logger.Warn($"程序目录不可写：{dir}：{ex.Message}");
            throw new UpdateException("当前程序目录没有写入权限。请以管理员身份运行 RotoPad 后重试，或前往 GitHub 手动下载更新包。");
        }
    }

   /// <summary>一次下载并校验的结果：ZipPath 为本地文件路径，ChecksumVerified 表示是否真的完成了哈希比对。</summary>
    public sealed class UpdateDownloadResult
    {
        public string ZipPath { get; init; } = string.Empty;
        public bool ChecksumVerified { get; init; }
    }

    /// <summary>
    /// 下载更新 zip 到临时目录并做完整性校验：
    /// - 有 GitHub 资产 digest 或 SHA256 清单资产：必须匹配成功，格式不符 / 清单下载失败 / 哈希不一致一律抛 UpdateException 并删除文件，不静默跳过；
    /// - 发布方未提供任何校验信息时正常返回 ChecksumVerified=false，由 UI 据实提示。
    /// </summary>
    public static async Task<UpdateDownloadResult> DownloadAsync(UpdateInfo info, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.AssetDownloadUrl) || string.IsNullOrWhiteSpace(info.AssetName))
        {
            throw new UpdateException("该版本未提供可下载的 Windows 更新包，请前往 GitHub 手动下载。");
        }
        EnsureCanSelfUpdate();

        string safeName = string.Join("_", info.AssetName.Split(Path.GetInvalidFileNameChars()));
   // 每次下载使用独立目录，避免提醒窗与设置页同时更新时互相覆盖/删除对方的 zip 与 .part
        string dir = Path.Combine(Path.GetTempPath(), "RotoPadUpdate",
            SafeVersion(info.Version) + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string target = Path.Combine(dir, safeName);
        string partial = target + ".part";

        try
        {
            using var resp = await Http.GetAsync(info.AssetDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? info.AssetSize;
            await using (var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                long readTotal = 0;
   // ResponseHeadersRead 下 HttpClient.Timeout 不覆盖正文读取；用可重置的空闲超时防止服务器卡住时无限等待
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    readCts.CancelAfter(TimeSpan.FromSeconds(30));
                    int n;
                    try
                    {
                        n = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), readCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new UpdateException("下载更新包超时或连接中断，请检查网络后重试。");
                    }
                    if (n <= 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    readTotal += n;
                    progress?.Report(total > 0 ? Math.Clamp((double)readTotal / total, 0, 1) : -1);
                }
            }

            if (File.Exists(target))
            {
                File.Delete(target);
            }
            File.Move(partial, target);

            bool verified = await VerifyChecksumAsync(target, info, ct).ConfigureAwait(false);
            progress?.Report(1);
            return new UpdateDownloadResult { ZipPath = target, ChecksumVerified = verified };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            DeleteQuietly(partial);
            DeleteQuietly(target);
            throw new UpdateException("下载更新包超时或连接中断，请检查网络后重试。");
        }
        catch
        {
            DeleteQuietly(partial);
            DeleteQuietly(target);
            throw;
        }
    }

    private static string SafeVersion(string? version)
    {
        string s = string.IsNullOrWhiteSpace(version) ? "latest" : version!;
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }

    internal static async Task<bool> VerifyChecksumAsync(string zipPath, UpdateInfo info, CancellationToken ct)
    {
        string? expected = null;
        string sourceLabel = string.Empty;

        // 1) GitHub Releases API 直接给出的资产 digest（无需额外下载 sha256 文件；兼容带 sha256: 前缀的写法）
        string? digest = info.AssetSha256Digest?.Trim();
        if (digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            digest = digest[7..].Trim();
        }
        if (Sha256ChecksumParser.IsValidHex64(digest))
        {
            expected = digest!.ToUpperInvariant();
            sourceLabel = "GitHub 资产 digest";
        }
        else if (!string.IsNullOrWhiteSpace(info.ChecksumDownloadUrl))
        {
            // 2) 下载 SHA256 清单并严格解析 zip 对应条目；获取失败或未找到有效条目均视为失败，不静默放行
            string text;
            try
            {
                text = await Http.GetStringAsync(info.ChecksumDownloadUrl!, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Logger.Warn("更新校验：获取 SHA256 文件超时，已中止更新");
                DeleteQuietly(zipPath);
                throw new UpdateException("下载 SHA256 校验文件超时，已中止更新（未替换任何文件）。请检查网络后重试，或前往 GitHub 手动下载。");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Warn($"更新校验：获取 SHA256 文件失败，已中止更新：{ex.Message}");
                DeleteQuietly(zipPath);
                throw new UpdateException("无法下载 SHA256 校验文件，已中止更新（未替换任何文件）。请检查网络后重试，或前往 GitHub 手动下载。");
            }

            if (!Sha256ChecksumParser.TryParseExpectedHash(text, info.AssetName, out expected))
            {
                Logger.Warn($"更新校验：SHA256 文件中未找到 {info.AssetName} 的有效条目，已中止更新");
                DeleteQuietly(zipPath);
                throw new UpdateException($"SHA256 校验文件中未找到「{info.AssetName}」对应的有效哈希（请确认校验文件对应的是 zip 包本身），已中止更新。可前往 GitHub 手动下载核对。");
            }
            expected = expected.ToUpperInvariant();
            sourceLabel = "SHA256 清单文件";
        }
        else if (info.AssetDigestInvalid)
        {
            Logger.Warn("更新校验：Release 资产 digest 格式无法识别，已中止更新");
            DeleteQuietly(zipPath);
            throw new UpdateException("Release 提供的资产 SHA256 digest 格式无法识别，已中止更新（未替换任何文件）。可前往 GitHub 手动下载核对。");
        }
        else
        {
            Logger.Info($"发布 {info.TagName} 未提供 SHA256 校验信息（digest / sha256 文件），按 HTTPS 下载结果继续");
            return false;
        }

        string actual;
        await using (var stream = File.OpenRead(zipPath))
        {
            actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        }

        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            DeleteQuietly(zipPath);
            throw new UpdateException("更新包 SHA256 校验失败，已删除下载文件。请稍后重试或前往 GitHub 手动下载。");
        }

        Logger.Info($"更新包校验通过（{sourceLabel}）：{info.AssetName} SHA256={actual}");
        return true;
    }

    private static void DeleteQuietly(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    /// <summary>启动独立更新辅助进程并返回其进程对象；调用方通过未保存编辑器预检后请求主程序退出。</summary>
    public static Process StartUpdater(string zipPath, string? appDirectory = null, string? exeName = null)
    {
        string exe = Environment.ProcessPath ?? throw new UpdateException("无法定位当前程序文件，无法启动更新。");
        string dir = appDirectory ?? Path.GetDirectoryName(exe) ?? Path.GetTempPath();
        string name = exeName ?? Path.GetFileName(exe);

        string workDir = Path.Combine(Path.GetTempPath(), "RotoPadUpdate", "apply-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        string scriptPath = Path.Combine(workDir, "apply-update.ps1");
        string logPath = Path.Combine(workDir, "update.log");
        File.WriteAllText(scriptPath, UpdaterScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        string psHost = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(psHost)) psHost = "powershell.exe";

        var psi = new ProcessStartInfo
        {
            FileName = psHost,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = dir
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-WindowStyle");
        psi.ArgumentList.Add("Hidden");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);
        psi.ArgumentList.Add("-ProcessId");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        long startFileTimeUtc = 0;
        try
        {
            using var self = Process.GetCurrentProcess();
            startFileTimeUtc = self.StartTime.ToUniversalTime().ToFileTimeUtc();
        }
        catch { /* 取不到启动时间时退化为仅按 PID 判断 */ }
        psi.ArgumentList.Add("-ProcessStartFileTimeUtc");
        psi.ArgumentList.Add(startFileTimeUtc.ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-ZipPath");
        psi.ArgumentList.Add(zipPath);
        psi.ArgumentList.Add("-AppDir");
        psi.ArgumentList.Add(dir);
        psi.ArgumentList.Add("-ExeName");
        psi.ArgumentList.Add(name);
        psi.ArgumentList.Add("-LogPath");
        psi.ArgumentList.Add(logPath);

        try
        {
            var proc = Process.Start(psi);
            if (proc is null) throw new InvalidOperationException("更新辅助进程未能启动");
            Logger.Info($"已启动更新辅助进程 PID={proc.Id}，日志={logPath}，等待主程序退出后替换文件");
            return proc;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "启动更新辅助进程失败");
            throw new UpdateException("无法启动更新辅助进程，请前往 GitHub 手动下载更新包。");
        }
    }

    public static void OpenRepository()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = RepositoryUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Logger.Warn($"打开 GitHub 项目主页失败：{ex.Message}");
            throw new UpdateException("无法打开浏览器，请手动访问：" + RepositoryUrl);
        }
    }

    private sealed class ReleaseDto
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; set; }
        [JsonPropertyName("assets")] public List<AssetDto>? Assets { get; set; }
    }

    private sealed class AssetDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; set; }
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
    }

    private const string UpdaterScript = """
param(
    [int]$ProcessId,
    [long]$ProcessStartFileTimeUtc = 0,
    [string]$ZipPath,
    [string]$AppDir,
    [string]$ExeName,
    [string]$LogPath
)
$ErrorActionPreference = 'Stop'
function Write-Log([string]$Message) {
    try {
        Add-Content -LiteralPath $LogPath -Value ("[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message) -Encoding UTF8
    } catch { }
}
function Test-OldProcessAlive {
    try {
        $p = Get-Process -Id $ProcessId -ErrorAction Stop
        if ($ProcessStartFileTimeUtc -gt 0) {
            try {
                $actual = $p.StartTime.ToUniversalTime().ToFileTimeUtc()
                if ([Math]::Abs($actual - $ProcessStartFileTimeUtc) -gt 10000000) { return $false } # PID 已被其它进程复用
            } catch { return $false }
        }
        return $true
    } catch { return $false }
}
function Copy-Merged([string]$Source, [string]$Destination) {
    if (-not (Test-Path -LiteralPath $Destination)) {
        if (Test-Path -LiteralPath $Source -PathType Container) {
            Copy-Item -LiteralPath $Source -Destination $Destination -Recurse -Force -ErrorAction Stop
        } else {
            Copy-Item -LiteralPath $Source -Destination $Destination -Force -ErrorAction Stop
        }
        return
    }
    if (Test-Path -LiteralPath $Source -PathType Container) {
        New-Item -ItemType Directory -Path $Destination -Force | Out-Null
        Get-ChildItem -LiteralPath $Source -Force -ErrorAction Stop | ForEach-Object {
            Copy-Merged -Source $_.FullName -Destination (Join-Path $Destination $_.Name)
        }
    } else {
        Copy-Item -LiteralPath $Source -Destination $Destination -Force -ErrorAction Stop
    }
}
$processExited = $false
$stage = $null
$backup = $null
try {
    Write-Log "等待旧进程退出 ProcessId=$ProcessId"
    for ($i = 0; $i -lt 150; $i++) {
        if (-not (Test-OldProcessAlive)) { break }
        Start-Sleep -Milliseconds 200
    }

    # 循环结束必须复查进程是否真的已退出：若仍存活（如 WPF Shutdown 被取消），绝不覆盖运行中的文件、也绝不重启第二个实例
    $stillAlive = Test-OldProcessAlive
    if ($stillAlive) { throw "等待旧进程退出超时（30 秒），已安全中止更新，未修改任何程序文件。" }
    $processExited = $true

    Start-Sleep -Milliseconds 500
    if (-not (Test-Path -LiteralPath $ZipPath)) { throw "更新包不存在：$ZipPath" }

    $stage = Join-Path ([IO.Path]::GetTempPath()) ("RotoPad-stage-" + [Guid]::NewGuid().ToString('N'))
    Expand-Archive -LiteralPath $ZipPath -DestinationPath $stage -Force
    $source = $stage
    if (-not (Test-Path -LiteralPath (Join-Path $source $ExeName))) {
        $cand = Get-ChildItem -LiteralPath $stage -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName $ExeName) } | Select-Object -First 1
        if ($cand) { $source = $cand.FullName }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $source $ExeName))) { throw "更新包中未找到 $ExeName" }

    $excludeDirs = @('Data', 'Logs', 'backups')
    $backup = Join-Path ([IO.Path]::GetTempPath()) ("RotoPad-backup-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $backup -Force | Out-Null

    # 记录覆盖前已存在的顶层项名称，并备份原有文件及非排除子目录（保证回滚完整）
    $existingNames = @{}
    $existingFiles = @{}
    $existingDirs = @{}
    $basePrefix = $AppDir.TrimEnd('\') + '\'
    Get-ChildItem -LiteralPath $AppDir -Force | ForEach-Object {
        if ($_.PSIsContainer -and ($excludeDirs -contains $_.Name)) { return }
        $existingNames[$_.Name] = $true
        if ($_.PSIsContainer) {
            $existingDirs[$_.Name] = $true
            $prefix = $_.FullName.TrimEnd('\') + '\'
            $topName = $_.Name
            Get-ChildItem -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object {
                $rel = $topName + '\' + $_.FullName.Substring($prefix.Length)
                if ($_.PSIsContainer) { $existingDirs[$rel] = $true } else { $existingFiles[$rel] = $true }
            }
        } else {
            $existingFiles[$_.Name] = $true
        }
    }
    Get-ChildItem -LiteralPath $AppDir -Force | ForEach-Object {
        if ($_.PSIsContainer -and ($excludeDirs -contains $_.Name)) { return }
        Copy-Merged -Source $_.FullName -Destination (Join-Path $backup $_.Name)
    }

    try {
        $copySuccess = $false
        for ($attempt = 0; $attempt -lt 5 -and -not $copySuccess; $attempt++) {
            try {
                Get-ChildItem -LiteralPath $source -Force | ForEach-Object {
                    if ($_.PSIsContainer -and ($excludeDirs -contains $_.Name)) {
                        return
                    }
                    Copy-Merged -Source $_.FullName -Destination (Join-Path $AppDir $_.Name)
                }
                $copySuccess = $true
            } catch {
                if ($attempt -ge 4) { throw }
                Start-Sleep -Milliseconds 400
            }
        }
        Write-Log "覆盖完成"
    } catch {
        Write-Log ("覆盖失败，开始回滚：" + $_.Exception.Message)
        # 1) 删除本次复制过程中新增、覆盖前不存在的顶层项（避免半更新残留新文件）
        Get-ChildItem -LiteralPath $AppDir -Force | ForEach-Object {
            if ($excludeDirs -contains $_.Name) { return }
            if (-not $existingNames.ContainsKey($_.Name)) {
                $itemName = $_.Name
                try { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction Stop } catch { Write-Log ("清理新增项失败：" + $itemName) }
            }
        }
        # 1b) 已有目录内本次新增的文件/子目录也要清掉，否则半更新残留
        Get-ChildItem -LiteralPath $AppDir -Recurse -Force -File -ErrorAction SilentlyContinue | ForEach-Object {
            $rel = $_.FullName.Substring($basePrefix.Length)
            $top = $rel.Split('\')[0]
            if ($excludeDirs -contains $top) { return }
            if (-not $existingFiles.ContainsKey($rel)) {
                try { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop } catch { Write-Log ("清理新增文件失败：" + $rel) }
            }
        }
        Get-ChildItem -LiteralPath $AppDir -Recurse -Force -Directory -ErrorAction SilentlyContinue | Sort-Object -Property { $_.FullName.Length } -Descending | ForEach-Object {
            $rel = $_.FullName.Substring($basePrefix.Length)
            $top = $rel.Split('\')[0]
            if ($excludeDirs -contains $top) { return }
            if (-not $existingDirs.ContainsKey($rel)) {
                try { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop } catch { Write-Log ("清理新增目录失败：" + $rel) }
            }
        }
        # 2) 从备份恢复覆盖前的全部原有文件与子目录（包括原本存在但本次被改写的同名新文件）
        Get-ChildItem -LiteralPath $backup -Force | ForEach-Object {
            $backupItem = $_
            try { Copy-Merged -Source $backupItem.FullName -Destination (Join-Path $AppDir $backupItem.Name) } catch { Write-Log ("回滚恢复失败：" + $backupItem.Name) }
        }
        # 3) 回滚完成后以原路径重新启动旧版本程序
        Write-Log "回滚完成，重新启动原版本程序"
        Start-Process -FilePath (Join-Path $AppDir $ExeName) -WorkingDirectory $AppDir
        return
    }

    Remove-Item -LiteralPath $ZipPath -Force -ErrorAction SilentlyContinue
    Write-Log "更新成功，重新启动程序"
    Start-Process -FilePath (Join-Path $AppDir $ExeName) -WorkingDirectory $AppDir
} catch {
    Write-Log ("更新失败：" + $_.Exception.ToString())
    # 仅在旧进程已退出（进入过替换阶段前失败）时才兜底重启；原进程仍在运行时绝不拉起第二个实例
    if ($processExited) {
        try { Start-Process -FilePath (Join-Path $AppDir $ExeName) -WorkingDirectory $AppDir } catch { }
    }
} finally {
    if ($stage) { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
    if ($backup) { Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction SilentlyContinue }
}
""";
}

/// <summary>更新流程中面向用户的可读错误（消息可直接展示）。</summary>
public sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message)
    {
    }
}
