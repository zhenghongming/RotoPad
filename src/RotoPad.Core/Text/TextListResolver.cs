using System;
using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Core.Text;

/// <summary>
/// 文本列表解析：把 <see cref="SimpleActionDef"/> 统一成「有效文本项列表」。
/// 纯逻辑、可离线测试；视图层与执行器都只依赖这里，避免各自判断 TextList / Text 的优先级。
/// </summary>
public static class TextListResolver
{
   /// <summary>列表预览的最大字符数（超出截断并加省略号）。</summary>
    public const int MaxPreviewLength = 60;

   /// <summary>
   /// 取有效文本项：<c>TextList.Items</c> 里有非空白文本时以它为准；
   /// 否则把旧字段 <c>Text</c> 当成唯一一项（旧配置零迁移）。
   /// </summary>
    public static IReadOnlyList<TextListItem> EffectiveItems(SimpleActionDef? def)
    {
        var list = new List<TextListItem>();
        if (def is null)
        {
            return list;
        }

        if (def.TextList?.Items is { Count: > 0 })
        {
            foreach (var item in def.TextList.Items)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Text))
                {
                    continue;
                }

                list.Add(item);
            }
        }

        if (list.Count == 0 && !string.IsNullOrWhiteSpace(def.Text))
        {
            list.Add(new TextListItem { Text = def.Text });
        }

        return list;
    }

   /// <summary>是否需要弹列表：有效项多于 1 个（只有一项时直接输入，保持旧行为）。</summary>
    public static bool NeedsPicker(SimpleActionDef? def) => EffectiveItems(def).Count > 1;

   /// <summary>
   /// 列表显示用的单行预览：优先 <see cref="TextListItem.DisplayName"/>；
   /// 否则取文本第一行并截断到 <see cref="MaxPreviewLength"/> 字符（换行统一成空格）。
   /// </summary>
    public static string Preview(TextListItem? item)
    {
        if (item is null)
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(item.DisplayName))
        {
            return item.DisplayName.Trim();
        }

        return PreviewOf(item.Text);
    }

   /// <summary>把一段文本压成单行预览（去换行、截断加省略号）。</summary>
    public static string PreviewOf(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

   // 只取第一行：多行文本在列表里显示成一大段没有意义
        int newline = text.IndexOfAny(new[] { '\r', '\n' });
        string firstLine = newline >= 0 ? text[..newline] : text;

        firstLine = firstLine.Trim();
        if (firstLine.Length == 0)
        {
   // 文本以换行开头：退化成整段的单行形式
            firstLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
        }

        return firstLine.Length <= MaxPreviewLength
            ? firstLine
            : firstLine[..MaxPreviewLength] + "…";
    }

   /// <summary>右侧详情文本：字符数，多行时再带上行数。</summary>
    public static string Detail(TextListItem? item)
    {
        string text = item?.Text ?? string.Empty;
        if (text.Length == 0)
        {
            return string.Empty;
        }

        int lines = 1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                lines++;
            }
        }

        return lines > 1 ? $"{text.Length} 字 · {lines} 行" : $"{text.Length} 字";
    }
}
