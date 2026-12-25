using System;
using System.IO;

namespace RotoPad.Core.Scripting;

/// <summary>
/// 脚本外部引用（references）的路径解析。
/// 支持绝对路径与「相对 exe 所在目录」的相对路径：如 <c>.\Data\libs\abc.dll</c>、
/// <c>Data\libs\abc.dll</c> 均解析为 <c>&lt;exeDir&gt;\Data\libs\abc.dll</c>。
/// 这样动作里不必写死盘符/安装路径，整个程序目录搬走仍可用。
/// </summary>
public static class ScriptReferenceResolver
{
   /// <summary>
   /// 把用户填写的引用路径解析为绝对路径。
   /// 绝对路径原样返回（仅去首尾空白与成对引号）；相对路径基于 <paramref name="baseDir"/>（exe 目录）拼接并规范化。
   /// 路径非法时返回 null（由调用方记日志并跳过，不影响其它引用）。
   /// </summary>
    public static string? Resolve(string? rawPath, string baseDir)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        string path = rawPath.Trim();
        if (path.Length >= 2 &&
            ((path[0] == '"' && path[^1] == '"') || (path[0] == '\'' && path[^1] == '\'')))
        {
            path = path[1..^1].Trim();
        }

        if (path.Length == 0)
        {
            return null;
        }

        try
        {
            if (Path.IsPathRooted(path))
            {
                return path;
            }

            string root = string.IsNullOrWhiteSpace(baseDir) ? AppContext.BaseDirectory : baseDir;
            return Path.GetFullPath(Path.Combine(root, path));
        }
        catch
        {
            return null;
        }
    }
}
