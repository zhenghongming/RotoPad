using System;
using System.IO;
using System.Reflection;

namespace RotoPad.App.Infrastructure;

/// <summary>
/// 构建标识：把「是哪一次编译出来的程序」写成一行文字，用于启动日志与排障。
/// <para>
/// 背景：发布目录反复覆盖同一个 <c>RotoPad.exe</c> 时，文件大小、修改时间都可能与上一版一致，
/// 甚至源码没重新编译也会静默沿用旧产物 —— 一旦拿**旧 exe** 复测新改动，就会得出“改了没用”的错误结论。
/// 这里把 <c>AssemblyInformationalVersion</c>（编译期由 SourceRevisionId 注入，形如 <c>1.0.0+&lt;提交号&gt;</c>）
/// 与 exe 自身的时间戳一起打出来，肉眼即可确认跑的是哪一次构建。
/// </para>
/// </summary>
public static class BuildStamp
{
   /// <summary>应用版本号（去掉前导 v 与 +构建元数据，保留 -预发布后缀 如 <c>0.2.0-beta.1</c>，以便预发布版能收到正式版更新提示）；拿不到时回退程序集版本。</summary>
    public static string Version
    {
        get
        {
            try
            {
                var info = typeof(BuildStamp).Assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (!string.IsNullOrWhiteSpace(info))
                {
                    string s = RotoPad.Core.Models.UpdateVersion.Normalize(info);
                    if (s.Length > 0) return s;
                }
            }
            catch
            {
            }

            var v = typeof(BuildStamp).Assembly.GetName().Version;
            return v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

   /// <summary>提交号（取 <c>1.0.0+abc1234</c> 里 + 后面那一段；拿不到返回空串）。</summary>
    public static string Commit
    {
        get
        {
            try
            {
                var info = typeof(BuildStamp).Assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (string.IsNullOrWhiteSpace(info))
                {
                    return string.Empty;
                }

                int plus = info.IndexOf('+');
                if (plus < 0 || plus == info.Length - 1)
                {
                    return string.Empty;
                }

   // 有未提交改动时 SDK 会追加 "-dirty"，这里保留原样，正好能看出“工作区不干净”
                return info.Substring(plus + 1);
            }
            catch
            {
                return string.Empty;
            }
        }
    }

   /// <summary>exe 生成时间（本地时间，秒级）；取不到返回「未知」。</summary>
    public static string BuildTime
    {
        get
        {
            try
            {
                string? exe = Environment.ProcessPath;
                return !string.IsNullOrEmpty(exe) && File.Exists(exe)
                    ? File.GetLastWriteTime(exe).ToString("yyyy-MM-dd HH:mm:ss")
                    : "未知";
            }
            catch
            {
                return "未知";
            }
        }
    }

   /// <summary>一行可核对的描述，例如 <c>commit abc1234 / 生成 2026-12-14 00:40:12</c>。</summary>
    public static string Describe()
    {
        string commit = Commit;
        string head = string.IsNullOrEmpty(commit) ? "commit 未知" : "commit " + commit;
        string shortCommit = commit.Length > 12 ? commit[..12] : commit;
        return string.IsNullOrEmpty(commit)
            ? $"{head} / 生成 {BuildTime}"
            : $"commit {shortCommit} / 生成 {BuildTime}";
    }
}
