using System;

namespace RotoPad.Core.Models;

/// <summary>
/// 剪贴板格式名的归一与过滤匹配，纯函数、放 Core 以便离线测试。
/// <para>
/// 「等待剪贴板内容改变」模块探测出的格式叫 Text / Bitmap / Files / Unknown，
/// 而界面下拉与手册里的过滤值是 any / text / image / files。此前两边按字符串精确比较，
/// <c>image</c> 永远匹配不上 <c>Bitmap</c>，选了图片过滤就必然等到超时。
/// </para>
/// </summary>
public static class ClipboardFormats
{
   /// <summary>任意格式（不过滤）。</summary>
    public const string Any = "any";

   /// <summary>
   /// 把格式名归一到 filter 的取值：image / bitmap / picture → image，file / files → files，text → text，
   /// 其余原样转小写。无法识别返回空串。
   /// </summary>
    public static string Canonical(string? name)
    {
        string s = (name ?? string.Empty).Trim().ToLowerInvariant();
        return s switch
        {
            "image" or "bitmap" or "picture" or "图片" => "image",
            "file" or "files" or "文件" => "files",
            "text" or "文本" => "text",
            "" => string.Empty,
            _ => s
        };
    }

   /// <summary>探测到的格式是否满足过滤条件；过滤为空或 any 表示任意格式都满足。</summary>
    public static bool MatchesFilter(string? detected, string? filter)
    {
        string want = Canonical(filter);
        if (want.Length == 0 || want == Any)
        {
            return true;
        }

        return Canonical(detected) == want;
    }
}
