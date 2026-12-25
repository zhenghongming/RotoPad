using System;
using System.Collections.Generic;
using RotoPad.Core.Models;

namespace RotoPad.Core;

/// <summary>
/// 文本指令匹配（文本指令）。纯逻辑，无 WPF / Win32 依赖，可离线测试。
///
/// 输入模型：键盘钩子维护一个「当前词」缓冲区（从最近的终止符 / 光标移动之后起）。
/// 当用户敲下终止符（空格/回车/Tab）时提交该词。词形如「激活符 + 指令词」
/// （例如全局激活符为 '/' 时输入 "/date"）。本类据此匹配配置的文本指令。
/// </summary>
public static class TextCommandMatcher
{
   /// <summary>
   /// 在提交的词中匹配文本指令。
   /// </summary>
   /// <param name="word">提交的词（已含激活符，如 "/date"）。</param>
   /// <param name="activationChar">全局激活符；'\0' 表示无激活符（word 即指令词）。</param>
   /// <param name="commands">文本指令配置列表。</param>
   /// <param name="terminator">本次提交的终止符类型。</param>
   /// <returns>命中的指令；未命中或配置为空返回 null。</returns>
    public static TextCommand? Match(
        string word,
        char activationChar,
        IEnumerable<TextCommand>? commands,
        TextCommandTrigger terminator)
    {
        if (string.IsNullOrEmpty(word) || commands is null)
        {
            return null;
        }

        string cmdWord = word;
        if (activationChar != '\0')
        {
            if (word.Length == 0 || word[0] != activationChar)
            {
                return null;
            }

            cmdWord = word.Substring(1);
        }

        if (string.IsNullOrEmpty(cmdWord))
        {
            return null;
        }

        foreach (var c in commands)
        {
            if (c.Trigger != terminator)
            {
                continue;
            }

            if (string.Equals(c.Command, cmdWord, StringComparison.OrdinalIgnoreCase))
            {
                return c;
            }
        }

        return null;
    }

   /// <summary>
   /// 命中后需发送的 Backspace 次数（删除已输入的「激活符 + 指令词」）。
   /// 终止符总由钩子抑制、不进入应用，因此不计入。
   /// </summary>
   /// <param name="word">提交的词（已含激活符，如 "/date"）。</param>
   /// <param name="removeTyped">是否删除已输入文本（对应 <see cref="TextCommand.RemoveTyped"/>）。</param>
   /// <returns>Backspace 次数；removeTyped=false 时返回 0。</returns>
    public static int DeleteLength(string word, bool removeTyped)
    {
        if (!removeTyped)
        {
            return 0;
        }

        return word.Length;
    }
}
