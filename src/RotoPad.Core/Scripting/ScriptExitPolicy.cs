using System;
using System.IO;

namespace RotoPad.Core.Scripting;

/// <summary>
/// 脚本退出码判定：区分「真的失败」与「成功但退出码非 0」的已知特例。
///
/// 典型特例：<c>explorer.exe /select, "C:\path\file.exe"</c>（打开资源管理器并选中文件）
/// 成功执行后仍返回退出码 1（explorer.exe 把请求转交给已有 shell 进程后的固定行为），
/// cmd /c 会把这个 1 原样传播出来。若一律按非零退出报「脚本执行失败（退出码 1）」，
/// 用户会看到动作明明打开了文件夹却弹失败提示。
/// </summary>
public static class ScriptExitPolicy
{
   /// <summary>该退出码是否应视为成功（0，或 explorer 命令成功时的退出码 1）。</summary>
    public static bool IsSuccess(string? engine, string? script, int exitCode)
        => exitCode == 0 || IsBenignExplorerExit(engine, script, exitCode);

   /// <summary>
   /// 是否为已知的正常非零退出：cmd 引擎直接调用 explorer / explorer.exe 且退出码为 1。
   /// 仅限首命令为 explorer 的脚本，不影响其它命令的非零退出告警。
   /// </summary>
    public static bool IsBenignExplorerExit(string? engine, string? script, int exitCode)
    {
        if (exitCode != 1)
        {
            return false;
        }

        if (!string.Equals(engine, "cmd", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IsExplorerCommand(script);
    }

   /// <summary>脚本的第一个命令 token 是否为 explorer / explorer.exe（忽略前导 @、引号与大小写）。</summary>
    private static bool IsExplorerCommand(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return false;
        }

        string s = script.TrimStart();
        while (s.StartsWith('@'))
        {
            s = s[1..].TrimStart();
        }

        if (s.Length == 0)
        {
            return false;
        }

        string first;
        if (s[0] == '"')
        {
            int end = s.IndexOf('"', 1);
            first = end > 1 ? s[1..end] : s.Trim('"');
        }
        else
        {
            int end = s.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '&', '|', '>', '<', ',', ';' });
            first = end >= 0 ? s[..end] : s;
        }

        string fileName;
        try
        {
            fileName = Path.GetFileName(first.Trim());
        }
        catch
        {
            return false;
        }

        return fileName.Equals("explorer", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
    }
}
