using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;
using RotoPad.Core.Text;
using RotoPad.Storage.Json;

namespace RotoPad.App.Modules;

/// <summary>
/// 的 5 个组合动作模块：
/// 鼠标输入 / 获取系统路径 / 获取前台进程信息 / 图片与 Base64 互转 / 文本处理。
/// 文本处理的纯逻辑放在 Core.Text.TextProcessOps，便于离线测试直接覆盖。
/// </summary>

/// <summary>鼠标输入：移动/点击/滚轮/获取位置。坐标采用屏幕像素，原点为主屏左上角。</summary>
internal sealed class MouseInputModule : IActionModule
{
    public string Type => "MouseInput";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string op = ctx.GetParam("operation", "getPosition").Trim().ToLowerInvariant();
        try
        {
            NativeMethods.POINT cur = default;
            NativeMethods.GetCursorPos(out cur);

            switch (op)
            {
                case "moveby":
                {
                    int dx = FeatureModuleHelpers.ParseInt(ctx.GetParam("dx"));
                    int dy = FeatureModuleHelpers.ParseInt(ctx.GetParam("dy"));
                    NativeMethods.SetCursorPos(cur.x + dx, cur.y + dy);
                    break;
                }
                case "moveto":
                {
                    int x = FeatureModuleHelpers.ParseInt(ctx.GetParam("x"));
                    int y = FeatureModuleHelpers.ParseInt(ctx.GetParam("y"));
                    NativeMethods.SetCursorPos(x, y);
                    break;
                }
                case "click":
                {
                    string button = ctx.GetParam("button", "left").Trim().ToLowerInvariant();
                    int times = FeatureModuleHelpers.ParseInt(ctx.GetParam("times"), 1);
                    if (times < 1) times = 1;
                    FeatureModuleHelpers.PressModifiers(ctx);
                    try
                    {
                        (uint down, uint up) = ButtonFlags(button);
                        for (int i = 0; i < times; i++)
                        {
                            NativeMethods.MouseEvent(down);
                            NativeMethods.MouseEvent(up);
                        }
                    }
                    finally
                    {
                        FeatureModuleHelpers.ReleaseModifiers(ctx);
                    }
                    break;
                }
                case "wheel":
                {
                    int delta = FeatureModuleHelpers.ParseInt(ctx.GetParam("delta"), 1); // 正=向上滚
                    NativeMethods.MouseEvent(NativeMethods.MOUSEEVENTF_WHEEL, (uint)(delta * 120));
                    break;
                }
                case "getposition":
                default:
                    break;
            }

   // 输出当前光标位置（操作后的真实位置）
            NativeMethods.POINT after = default;
            NativeMethods.GetCursorPos(out after);
            r.Outputs["x"] = after.x;
            r.Outputs["y"] = after.y;
            r.Outputs["ok"] = true;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"MouseInput 失败：{ex.Message}");
        }

        return Task.FromResult(r);
    }

    private static (uint down, uint up) ButtonFlags(string button) => button switch
    {
        "right" => (NativeMethods.MOUSEEVENTF_RIGHTDOWN, NativeMethods.MOUSEEVENTF_RIGHTUP),
        "middle" => (NativeMethods.MOUSEEVENTF_MIDDLEDOWN, NativeMethods.MOUSEEVENTF_MIDDLEUP),
        _ => (NativeMethods.MOUSEEVENTF_LEFTDOWN, NativeMethods.MOUSEEVENTF_LEFTUP)
    };
}

/// <summary>获取系统特殊目录路径。</summary>
internal sealed class GetSystemPathModule : IActionModule
{
    public string Type => "GetSystemPath";

    private static readonly Dictionary<string, Environment.SpecialFolder> Map =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Desktop"] = Environment.SpecialFolder.Desktop,
            ["Documents"] = Environment.SpecialFolder.MyDocuments,
            ["Pictures"] = Environment.SpecialFolder.MyPictures,
            ["Music"] = Environment.SpecialFolder.MyMusic,
            ["Videos"] = Environment.SpecialFolder.MyVideos,
            ["AppData"] = Environment.SpecialFolder.ApplicationData,
            ["LocalAppData"] = Environment.SpecialFolder.LocalApplicationData,
            ["ProgramFiles"] = Environment.SpecialFolder.ProgramFiles,
            ["ProgramFilesX86"] = Environment.SpecialFolder.ProgramFilesX86,
            ["System"] = Environment.SpecialFolder.System,
            ["SystemX86"] = Environment.SpecialFolder.SystemX86,
            ["Windows"] = Environment.SpecialFolder.Windows,
            ["StartMenu"] = Environment.SpecialFolder.StartMenu,
            ["Startup"] = Environment.SpecialFolder.Startup,
            ["Templates"] = Environment.SpecialFolder.Templates,
            ["Fonts"] = Environment.SpecialFolder.Fonts,
            ["CommonDocuments"] = Environment.SpecialFolder.CommonDocuments,
            ["PublicDesktop"] = Environment.SpecialFolder.CommonDesktopDirectory,
            ["UserProfile"] = Environment.SpecialFolder.UserProfile
        };

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string folder = ctx.GetParam("folder", "Desktop").Trim();
        try
        {
            string path;
            if (folder.Equals("Downloads", StringComparison.OrdinalIgnoreCase))
            {
                path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
            else if (Map.TryGetValue(folder, out var sf))
            {
                path = Environment.GetFolderPath(sf);
            }
            else if (Enum.TryParse<Environment.SpecialFolder>(folder, true, out var parsed))
            {
                path = Environment.GetFolderPath(parsed);
            }
            else
            {
                r.Outputs["ok"] = false;
                r.Outputs["error"] = "未知 folder：" + folder;
                return Task.FromResult(r);
            }

            r.Outputs["path"] = path;
            r.Outputs["ok"] = true;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"GetSystemPath 失败：{ex.Message}");
        }

        return Task.FromResult(r);
    }
}

/// <summary>获取前台窗口所属进程信息（程序路径 / 进程名 / PID）。获取前台进程信息。</summary>
internal sealed class GetActiveProcessInfoModule : IActionModule
{
    public string Type => "GetActiveProcessInfo";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        try
        {
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                r.Outputs["ok"] = false;
                r.Outputs["success"] = false;
                r.Outputs["error"] = "无前台窗口";
                return Task.FromResult(r);
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            string path = string.Empty;
            string name = string.Empty;
            if (pid != 0)
            {
                try
                {
                    using var p = Process.GetProcessById((int)pid);
                    name = p.ProcessName;
                    try
                    {
                        path = p.MainModule?.FileName ?? string.Empty;
                    }
                    catch
                    {
   // 访问受限进程（如系统进程）可能没有 MainModule，忽略。
                    }
                }
                catch (Exception ex)
                {
                    r.Outputs["error"] = ex.Message;
                }
            }

            r.Outputs["path"] = path;
            r.Outputs["processName"] = name;
            r.Outputs["pid"] = (int)pid;
            r.Outputs["success"] = pid != 0;
            r.Outputs["ok"] = true;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"GetActiveProcessInfo 失败：{ex.Message}");
        }

        return Task.FromResult(r);
    }
}

/// <summary>图片与 Base64 互转。</summary>
internal sealed class ImageBase64Module : IActionModule
{
    public string Type => "ImageBase64";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct) =>
        Task.Run(() => ExecuteCore(ctx, ct), ct);

    private static ModuleResult ExecuteCore(StepContext ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var r = new ModuleResult();
        string mode = ctx.GetParam("mode", "encode").Trim().ToLowerInvariant();
        try
        {
            if (mode == "encode")
            {
                byte[] bytes;
                int w = 0, h = 0;
                string filePath = ctx.GetParam("imagePath");
                string b64 = ctx.GetParam("base64");

                if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
                {
                    using var img = Image.FromFile(filePath);
                    w = img.Width;
                    h = img.Height;
                    using var ms = new MemoryStream();
                    img.Save(ms, ImageFormat.Png);
                    bytes = ms.ToArray();
                }
                else if (!string.IsNullOrWhiteSpace(b64))
                {
                    bytes = Convert.FromBase64String(b64.Trim());
                    using var img = Image.FromStream(new MemoryStream(bytes));
                    w = img.Width;
                    h = img.Height;
                }
                else
                {
                    r.Outputs["ok"] = false;
                    r.Outputs["error"] = "未提供 imagePath 或 base64";
                    return r;
                }

                string outB64 = Convert.ToBase64String(bytes);
                r.Outputs["base64"] = outB64;
                r.Outputs["width"] = w;
                r.Outputs["height"] = h;

                string save = ctx.GetParam("savePath");
                if (!string.IsNullOrWhiteSpace(save))
                {
                    File.WriteAllBytes(save, bytes);
                }

                r.Outputs["ok"] = true;
            }
            else // decode
            {
                string b64 = ctx.GetParam("base64");
                if (string.IsNullOrWhiteSpace(b64))
                {
                    r.Outputs["ok"] = false;
                    r.Outputs["error"] = "未提供 base64";
                    return r;
                }

                byte[] bytes = Convert.FromBase64String(b64.Trim());

   // 解码时用 imagePath 作为输出保存位置（可选）；未指定则存到 Data/Images。
                string outPath = ctx.GetParam("imagePath");
                if (string.IsNullOrWhiteSpace(outPath))
                {
                    string dir = Path.Combine(AppDataLocations.BaseDir, "Data", "Images");
                    Directory.CreateDirectory(dir);
                    outPath = Path.Combine(dir, $"img_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                }

                File.WriteAllBytes(outPath, bytes);
                using var img = Image.FromFile(outPath);
                r.Outputs["imagePath"] = outPath;
                r.Outputs["base64"] = b64;
                r.Outputs["width"] = img.Width;
                r.Outputs["height"] = img.Height;
                r.Outputs["ok"] = true;
            }
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"ImageBase64 失败：{ex.Message}");
        }

        return r;
    }
}

/// <summary>文本处理：大小写 / 反转 / 截取 / 替换 / 编解码 / 哈希 / 中文数字 / 换行处理等。</summary>
internal sealed class TextProcessModule : IActionModule
{
    public string Type => "TextProcess";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct) =>
        Task.Run(() => ExecuteCore(ctx, ct), ct);

    private static ModuleResult ExecuteCore(StepContext ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var r = new ModuleResult();
        string op = ctx.GetParam("operation", "toupper").Trim().ToLowerInvariant();
        string text = ctx.GetParam("text");
        try
        {
            string result = op switch
            {
                "toupper" => TextProcessOps.ToUpper(text),
                "tolower" => TextProcessOps.ToLower(text),
                "reverse" => TextProcessOps.Reverse(text),
                "trim" => TextProcessOps.Trim(text, ctx.GetParam("mode")),
                "trimstart" => TextProcessOps.Trim(text, "start"),
                "trimend" => TextProcessOps.Trim(text, "end"),
                "substring" => TextProcessOps.Substring(
                    text, FeatureModuleHelpers.ParseInt(ctx.GetParam("start")),
                    FeatureModuleHelpers.ParseNullableInt(ctx.GetParam("length"))),
                "replace" => TextProcessOps.Replace(text, ctx.GetParam("old"), ctx.GetParam("newValue")),
                "remove" => TextProcessOps.Remove(
                    text, FeatureModuleHelpers.ParseInt(ctx.GetParam("start")),
                    FeatureModuleHelpers.ParseNullableInt(ctx.GetParam("length"))),
                "insert" => TextProcessOps.Insert(
                    text, FeatureModuleHelpers.ParseInt(ctx.GetParam("index")), ctx.GetParam("text2")),
                "append" => TextProcessOps.Append(text, ctx.GetParam("text2")),
                "prepend" => TextProcessOps.Prepend(text, ctx.GetParam("text2")),
                "urlencode" => TextProcessOps.UrlEncode(text),
                "urldecode" => TextProcessOps.UrlDecode(text),
                "htmlencode" => TextProcessOps.HtmlEncode(text),
                "htmldecode" => TextProcessOps.HtmlDecode(text),
                "base64encode" => TextProcessOps.Base64Encode(text),
                "base64decode" => TextProcessOps.Base64Decode(text),
                "escapejson" => TextProcessOps.EscapeJson(text),
                "unescapeunicode" => TextProcessOps.UnescapeUnicode(text),
                "convertencoding" => TextProcessOps.ConvertEncoding(
                    text, ctx.GetParam("from"), ctx.GetParam("to")),
                "removeblanklines" => TextProcessOps.RemoveBlankLines(text),
                "mergeblanklines" => TextProcessOps.MergeBlankLines(text),
                "sortlinesasc" => TextProcessOps.SortLines(text, false),
                "sortlinesdesc" => TextProcessOps.SortLines(text, true),
                "reverselines" => TextProcessOps.ReverseLines(text),
                "totitlecase" => TextProcessOps.ToTitleCase(text),
                "formatjson" => TextProcessOps.FormatJson(text),
                "md5" => TextProcessOps.Md5(text),
                "sha1" => TextProcessOps.Sha1(text),
                "sha256" => TextProcessOps.Sha256(text),
                "padleft" => TextProcessOps.PadLeft(
                    text, FeatureModuleHelpers.ParseInt(ctx.GetParam("width")),
                    FeatureModuleHelpers.ParseChar(ctx.GetParam("padChar"))),
                "padright" => TextProcessOps.PadRight(
                    text, FeatureModuleHelpers.ParseInt(ctx.GetParam("width")),
                    FeatureModuleHelpers.ParseChar(ctx.GetParam("padChar"))),
                "expandenvvars" => TextProcessOps.ExpandEnvVars(text),
                "numbertochinesecapital" => TextProcessOps.NumberToChineseCapital(
                    FeatureModuleHelpers.ParseDecimal(text)),
                "numbertochinesesimple" => TextProcessOps.NumberToChineseSimple(
                    FeatureModuleHelpers.ParseDecimal(text)),
                "chinesetonumber" =>
                    TextProcessOps.ChineseToNumber(text) is { } v
                        ? v.ToString(CultureInfo.InvariantCulture)
                        : string.Empty,
                _ => throw new NotSupportedException("未知 operation：" + op)
            };

            r.Outputs["result"] = result;
            r.Outputs["ok"] = true;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"TextProcess({op}) 失败：{ex.Message}");
        }

        return r;
    }
}

/// <summary>获取剪贴板里的图片。输出图片路径 / Base64 / 宽高。</summary>
internal sealed class GetClipboardImageModule : IActionModule
{
    public string Type => "GetClipboardImage";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        try
        {
            BitmapSource? img = FeatureModuleHelpers.GetClipboardImageSafe();
            if (img is null)
            {
                r.Outputs["ok"] = false;
                r.Outputs["error"] = "剪贴板中没有图片";
                return Task.FromResult(r);
            }

            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(img));
                enc.Save(ms);
                bytes = ms.ToArray();
            }

            string savePath = ctx.GetParam("savePath");
            if (string.IsNullOrWhiteSpace(savePath))
            {
                string dir = Path.Combine(AppDataLocations.BaseDir, "Data", "Images");
                Directory.CreateDirectory(dir);
                savePath = Path.Combine(dir, $"clip_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            }

            File.WriteAllBytes(savePath, bytes);

            r.Outputs["imagePath"] = savePath;
            r.Outputs["base64"] = Convert.ToBase64String(bytes);
            r.Outputs["width"] = img.PixelWidth;
            r.Outputs["height"] = img.PixelHeight;
            r.Outputs["ok"] = true;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"GetClipboardImage 失败：{ex.Message}");
        }

        return Task.FromResult(r);
    }
}

/// <summary>等待剪贴板内容改变。轮询直到内容变化或超时。</summary>
internal sealed class WaitClipboardChangeModule : IActionModule
{
    public string Type => "WaitClipboardChange";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        try
        {
            int timeout = FeatureModuleHelpers.ParseInt(ctx.GetParam("timeout"), 5000);
            if (timeout < 0) timeout = 0;
            string fmtFilter = (ctx.GetParam("format", "any") ?? "any").Trim().ToLowerInvariant();
            bool stopOnTimeout = !string.Equals(ctx.GetParam("stopOnTimeout", "true"), "false", StringComparison.OrdinalIgnoreCase);

            string initial = Snapshot();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int poll = 100;
            bool changed = false;
            string detected = string.Empty;

            while (sw.ElapsedMilliseconds < timeout)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(poll, ct);
                if (Snapshot() != initial)
                {
                    detected = DetectFormat();
   // 若指定了格式过滤且变化后的格式不匹配，则视为未变化，继续等待。
                    if (!MatchesFilter(detected, fmtFilter))
                    {
                        continue;
                    }

                    changed = true;
                    break;
                }
            }

            r.Outputs["changed"] = changed;
            r.Outputs["timedOut"] = !changed;
            r.Outputs["format"] = changed ? detected : string.Empty;
            if (changed && detected == "Text")
            {
                r.Outputs["text"] = FeatureModuleHelpers.GetClipboardTextSafe() ?? string.Empty;
            }

            r.Outputs["ok"] = true;

            if (!changed && stopOnTimeout)
            {
                r.Signal = FlowSignal.Stop; // 超时且要求中止：停止后续步骤
            }
        }
        catch (OperationCanceledException)
        {
            r.Outputs["changed"] = false;
            r.Outputs["timedOut"] = true;
            r.Outputs["ok"] = false;
        }
        catch (Exception ex)
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = ex.Message;
            Logger.Warn($"WaitClipboardChange 失败：{ex.Message}");
        }

        return r;
    }

    private static string Snapshot()
    {
   // 指纹：文本稳定哈希 + 是否含图片 + 是否含文件，避免内容相同但指针不同导致误判。
        string text = FeatureModuleHelpers.GetClipboardTextSafe() ?? string.Empty;
        bool hasImage = FeatureModuleHelpers.ClipboardContainsImage();
        bool hasFiles = FeatureModuleHelpers.ClipboardContainsFileDrop();
        return $"T:{StableHash(text)}|I:{hasImage}|F:{hasFiles}";
    }

    private static string DetectFormat()
    {
        if (FeatureModuleHelpers.ClipboardContainsFileDrop()) return "Files";
        if (FeatureModuleHelpers.ClipboardContainsImage()) return "Bitmap";
        if (FeatureModuleHelpers.GetClipboardTextSafe() is { Length: > 0 }) return "Text";
        return "Unknown";
    }

   /// <summary>
   /// 过滤值按界面下拉的词表（any / text / image / files）匹配，与探测结果的写法（Text / Bitmap / Files）无关。
   /// 此前是字符串精确比较，下拉里的 image 永远对不上 Bitmap，选了图片过滤必然等到超时。
   /// </summary>
    private static bool MatchesFilter(string detected, string filter) =>
        ClipboardFormats.MatchesFilter(detected, filter);

    private static int StableHash(string s)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (char c in s)
            {
                h ^= c;
                h *= 16777619;
            }

            return (int)h;
        }
    }
}

/// <summary>按键操作：获取按键状态 / 按下按键 / 抬起按键。
/// 参数 operation: getState(获取按键状态) / down(按下按键) / up(抬起按键)；
/// key: 按键名（A / Enter / F1 / Ctrl / 0x41 / 65 / VK_A 等，由 KeyNameResolver 解析）；
/// modifiers: 可选修饰键列表（ctrl+shift 等，按下/抬起时一并处理）。
/// 输出：isDown(是否按下) / isLocked(是否锁定，仅 CapsLock/NumLock/ScrollLock 有效) / ok(操作是否成功)。</summary>
internal sealed class KeyOperationModule : IActionModule
{
    public string Type => "KeyOperation";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string op = ctx.GetParam("operation", "getState").Trim().ToLowerInvariant();
        string keyName = ctx.GetParam("key").Trim();

        if (!KeyNameResolver.TryResolve(keyName, out ushort vk))
        {
            r.Outputs["ok"] = false;
            r.Outputs["error"] = $"无法识别按键名：{keyName}";
            return Task.FromResult(r);
        }

        bool ok = true;
        switch (op)
        {
            case "getstate":
            {
   // 实时按下状态：GetAsyncKeyState 高位(0x8000)
                short asyncState = NativeMethods.GetAsyncKeyState(vk);
                bool isDown = (asyncState & 0x8000) != 0;
   // 切换（锁定）状态：GetKeyState 低位(0x0001)，CapsLock/NumLock/ScrollLock 有效
                short syncState = NativeMethods.GetKeyState(vk);
                bool isLocked = (syncState & 0x0001) != 0;
                r.Outputs["isDown"] = isDown;
                r.Outputs["isLocked"] = isLocked;
                break;
            }
            case "down":
            {
                PressModifiers(ctx);
                NativeMethods.KeyEvent(vk, up: false);
                break;
            }
            case "up":
            {
                NativeMethods.KeyEvent(vk, up: true);
                ReleaseModifiers(ctx);
                break;
            }
            default:
            {
                ok = false;
                r.Outputs["error"] = $"未知的按键操作：{op}";
                break;
            }
        }

        r.Outputs["ok"] = ok;
        return Task.FromResult(r);
    }

    private static void PressModifiers(StepContext ctx)
    {
        foreach (var mvk in ResolveModifiers(ctx))
        {
            NativeMethods.KeyEvent(mvk, up: false);
        }
    }

    private static void ReleaseModifiers(StepContext ctx)
    {
   // 逆序释放，避免顺序影响（一般无副作用，但更严谨）
        var list = ResolveModifiers(ctx);
        for (int i = list.Count - 1; i >= 0; i--)
        {
            NativeMethods.KeyEvent(list[i], up: true);
        }
    }

    private static List<ushort> ResolveModifiers(StepContext ctx)
    {
        var result = new List<ushort>();
        string m = ctx.GetParam("modifiers", "none").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(m) || m == "none") return result;
        var parts = m.Split(new[] { '+', ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in parts)
        {
            if (KeyNameResolver.TryResolve(p, out ushort mvk))
            {
                result.Add(mvk);
            }
        }
        return result;
    }
}

/// <summary>显示进度条：创建进度条 / 更新进度 / 去除进度条。
/// 复用 ProgressWindowHelper 单例（非阻塞窗口；采用单一共享进度窗口，与现有 ProgressBar 模块保持一致）。
/// 参数 operation: show(创建) / update(更新) / close(去除)；value: 百分比 0-100；title: 标题；text: 说明文字（兼容 message 别名）。
/// 输出：ok(操作是否成功)。</summary>
internal sealed class ReportProgressModule : IActionModule
{
    public string Type => "ReportProgress";

    public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
        var r = new ModuleResult();
        string op = ctx.GetParam("operation", "show").Trim().ToLowerInvariant();

        switch (op)
        {
            case "show":
            case "update":
            {
                int value = FeatureModuleHelpers.ParseInt(ctx.GetParam("value"), 0);
                value = Math.Max(0, Math.Min(100, value));
                string title = ctx.GetParam("title", "进度");
                string text = ctx.GetParam("text");
                if (string.IsNullOrEmpty(text)) text = ctx.GetParam("message");
                ProgressWindowHelper.ShowOrUpdate(value, title, text);
                r.Outputs["ok"] = true;
                break;
            }
            case "close":
            {
                ProgressWindowHelper.Close();
                r.Outputs["ok"] = true;
                break;
            }
            default:
            {
                r.Outputs["ok"] = false;
                r.Outputs["error"] = $"未知的进度条操作：{op}";
                break;
            }
        }

        return Task.FromResult(r);
    }
}

/// <summary>
/// 循环鼠标单击（自动点击器）。单一窗口集成「设置表单 + 运行态」：
///  1) 弹出设置窗口（默认屏幕居中）：循环次数 / 点击间隔(秒) / 鼠标键(下拉)，预填参数默认值；
///  2) 用户点「开始」后窗口切到右下角运行态，倒计时 confirmSeconds 秒（默认 3，给用户移鼠标到目标位置）；
///  3) 倒计时结束后每 interval 秒在当前光标位置合成一次单击，直至达到 count 次；
///  4) 运行中无取消按钮，改为右下角进度提示（非通知区域气泡）；按 Esc(0x1B)/Q(0x51) 即时取消——
///     后台线程每 50ms 轮询 GetAsyncKeyState，且同时检测「当前按下」(0x8000) 与「自上次调用后按过」(0x0001)
///     低位，避免仅检测高位时「轻点」被漏判（旧版无法取消的根因）；
///  5) 结束显示结果并 3 秒自动关闭。
/// 输出：clicked(实际单击次数) / cancelled(是否由用户取消)。
/// </summary>
internal sealed class AutoClickerModule : IActionModule
{
    private const int VK_ESCAPE = 0x1B;
    private const int VK_Q = 0x51;

    public string Type => "AutoClicker";

    public async Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
    {
   // 参数仅作为表单预填默认值
        int defCount = Math.Max(1, FeatureModuleHelpers.ParseInt(ctx.GetParam("count"), 50));
        double defInterval = Math.Max(0.05, FeatureModuleHelpers.ParseDouble(ctx.GetParam("interval"), 2));
        string defButton = (ctx.GetParam("button").Trim().ToLowerInvariant() is { Length: > 0 } b ? b : "left");
        int confirmSeconds = Math.Max(1, FeatureModuleHelpers.ParseInt(ctx.GetParam("confirmSeconds"), 3));
        string defButtonLabel = defButton switch { "right" => "右键", "middle" => "中键", _ => "左键" };

        var app = System.Windows.Application.Current;
        if (app is null)
            return new ModuleResult { Outputs = { ["clicked"] = 0, ["cancelled"] = true } };

   // ---- 单一窗口：先显示设置表单（UI 线程创建并显示） ----
        var win = await app.Dispatcher.InvokeAsync(() =>
        {
            var w = new AutoClickerWindow(defCount, defInterval, defButtonLabel);
            w.Show();
            return w;
        });
        if (win is null)
            return new ModuleResult { Outputs = { ["clicked"] = 0, ["cancelled"] = true } };

   // 等待用户点击「开始」/「取消」或关闭窗口（TCS 由 UI 线程完成，非阻塞）
        var sr = await win.WaitForStartAsync().ConfigureAwait(false);
        if (!sr.Started)
        {
            await app.Dispatcher.InvokeAsync(() => { if (win.IsVisible) win.Close(); });
            return new ModuleResult { Outputs = { ["clicked"] = 0, ["cancelled"] = true } };
        }

        int count = sr.Count;
        double intervalSec = sr.Interval;
        string buttonName = sr.Button;
        int intervalMs = (int)Math.Round(intervalSec * 1000);

        (uint down, uint up) = buttonName switch
        {
            "right" => (NativeMethods.MOUSEEVENTF_RIGHTDOWN, NativeMethods.MOUSEEVENTF_RIGHTUP),
            "middle" => (NativeMethods.MOUSEEVENTF_MIDDLEDOWN, NativeMethods.MOUSEEVENTF_MIDDLEUP),
            _ => (NativeMethods.MOUSEEVENTF_LEFTDOWN, NativeMethods.MOUSEEVENTF_LEFTUP)
        };
        string buttonLabel = buttonName switch { "right" => "右键", "middle" => "中键", _ => "左键" };

   // ---- 运行：后台线程跑循环（高频轮询 Esc/Q），UI 更新经窗口内部调度回 UI 线程 ----
        return await Task.Run(() => RunLoopAsync(app, win, count, intervalMs, down, up, buttonLabel, confirmSeconds, ct), ct);
    }

    private static ModuleResult RunLoopAsync(
        System.Windows.Application app, AutoClickerWindow win,
        int count, int intervalMs, uint mouseDown, uint mouseUp, string buttonLabel,
        int confirmSeconds, CancellationToken ct)
    {
        int clicked = 0;
        bool cancelled = false;

        try
        {
            win.EnterRunningMode();

   // ---- 倒计时 ----
            for (int i = confirmSeconds; i >= 1; i--)
            {
                if (win.IsAborted() || ct.IsCancellationRequested) { cancelled = true; break; }
                if (IsCancelKeyPressed()) { cancelled = true; break; }
                win.ShowCountdown(i, count, intervalMs / 1000.0, buttonLabel);
                if (!WaitWithCancel(1000, ct, win)) { cancelled = true; break; }
            }

   // ---- 循环单击 ----
            if (!cancelled)
            {
                for (int i = 0; i < count; i++)
                {
                    if (win.IsAborted() || ct.IsCancellationRequested) { cancelled = true; break; }
                    if (IsCancelKeyPressed()) { cancelled = true; break; }

                    NativeMethods.MouseEvent(mouseDown, 0);
                    NativeMethods.MouseEvent(mouseUp, 0);
                    clicked++;

                    if (i < count - 1)
                    {
                        win.ShowProgress(clicked, count, buttonLabel);
                        if (!WaitWithCancel(intervalMs, ct, win)) { cancelled = true; break; }
                    }
                }
            }
        }
        catch (ObjectDisposedException)
        {
   // 运行过程中窗口被用户关闭
            cancelled = true;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

   // ---- 结果 ----
        string msg = cancelled
            ? $"已取消自动单击（已完成 {clicked} 次）"
            : $"自动单击完成（共 {count} 次）";

        Logger.Info($"[AutoClicker] 结束：cancelled={cancelled}, clicked={clicked}/{count}, aborted={win.IsAborted()}");

        if (!win.IsAborted())
        {
            try { win.ShowResult(msg); }
            catch (ObjectDisposedException) { /* 窗口已关，忽略 */ }
        }

        return new ModuleResult { Outputs = { ["clicked"] = clicked, ["cancelled"] = cancelled } };
    }

   /// <summary>每 50ms 轮询一次取消键；返回 false 表示已取消或令牌已触发。</summary>
    private static bool WaitWithCancel(int totalMs, CancellationToken ct, AutoClickerWindow win)
    {
        int remaining = totalMs;
        while (remaining > 0)
        {
            if (ct.IsCancellationRequested || win.IsAborted()) return false;
            int step = Math.Min(50, remaining);
            Thread.Sleep(step);
            if (IsCancelKeyPressed()) return false;
            remaining -= step;
        }
        return true;
    }

   /// <summary>
   /// 检测 Esc(0x1B)/Q(0x51)。同时看高位(0x8000=当前按下)与低位(0x0001=自上次调用后按过)，
   /// 以捕捉「轻点」——旧版只判高位且仅每轮查一次，导致快速点按被漏判、无法取消。
   /// </summary>
    private static bool IsCancelKeyPressed()
    {
        short esc = NativeMethods.GetAsyncKeyState(VK_ESCAPE);
        short q = NativeMethods.GetAsyncKeyState(VK_Q);
        return (esc & 0x8001) != 0 || (q & 0x8001) != 0;
    }
}

/// <summary>模块共用的参数解析小工具。</summary>
internal static class FeatureModuleHelpers
{
    public static int ParseInt(string s, int fallback = 0)
    {
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        {
            return v;
        }

        return fallback;
    }

    public static double ParseDouble(string s, double fallback = 0)
    {
        if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double v))
        {
            return v;
        }

        return fallback;
    }

    public static int? ParseNullableInt(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) return v;
        return null;
    }

    public static decimal ParseDecimal(string s, decimal fallback = 0)
    {
        if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal v))
        {
            return v;
        }

        return fallback;
    }

    public static char ParseChar(string s) =>
        string.IsNullOrEmpty(s) ? ' ' : s[0];

    public static void PressModifiers(StepContext ctx)
    {
        string m = ctx.GetParam("modifiers", "none").Trim().ToLowerInvariant();
        if (m.Contains("ctrl")) NativeMethods.KeyEvent((ushort)NativeMethods.VK_CONTROL, false);
        if (m.Contains("shift")) NativeMethods.KeyEvent((ushort)NativeMethods.VK_SHIFT, false);
    }

    public static void ReleaseModifiers(StepContext ctx)
    {
        string m = ctx.GetParam("modifiers", "none").Trim().ToLowerInvariant();
        if (m.Contains("shift")) NativeMethods.KeyEvent((ushort)NativeMethods.VK_SHIFT, true);
        if (m.Contains("ctrl")) NativeMethods.KeyEvent((ushort)NativeMethods.VK_CONTROL, true);
    }

   // ---- 剪贴板读取（需 STA 线程；跨线程时封送到 UI 线程，与 ClipboardImageHelper 一致） ----

    public static BitmapSource? GetClipboardImageSafe()
    {
        var app = System.Windows.Application.Current;
        BitmapSource? Read() => System.Windows.Clipboard.GetImage();
        if (app is null || app.Dispatcher.CheckAccess()) return Read();
        return (BitmapSource?)app.Dispatcher.Invoke(Read);
    }

    public static string? GetClipboardTextSafe()
    {
        var app = System.Windows.Application.Current;
        string? Read()
        {
            try { return System.Windows.Clipboard.GetText(); }
            catch { return null; }
        }

        if (app is null || app.Dispatcher.CheckAccess()) return Read();
        return (string?)app.Dispatcher.Invoke(Read);
    }

    public static bool ClipboardContainsImage()
    {
        var app = System.Windows.Application.Current;
        bool Read()
        {
            try { return System.Windows.Clipboard.ContainsImage(); }
            catch { return false; }
        }

        if (app is null || app.Dispatcher.CheckAccess()) return Read();
        return (bool)app.Dispatcher.Invoke(Read);
    }

    public static bool ClipboardContainsFileDrop()
    {
        var app = System.Windows.Application.Current;
        bool Read()
        {
            try { return System.Windows.Clipboard.ContainsFileDropList(); }
            catch { return false; }
        }

        if (app is null || app.Dispatcher.CheckAccess()) return Read();
        return (bool)app.Dispatcher.Invoke(Read);
    }
}
