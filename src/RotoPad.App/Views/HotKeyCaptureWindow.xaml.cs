using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using RotoPad.Core.Models;

namespace RotoPad.App.Views;

/// <summary>
/// 快捷键捕获对话框：用户在框内按下组合键，实时预览；
/// 要求至少包含一个修饰键（Ctrl/Alt/Shift/Win），否则忽略。
/// - 确定：ResultCombo = 捕获到的组合（如 "Ctrl+Alt+K"）；
/// - 清除：ResultCombo = ""（调用方据此清除该动作的快捷键）；
/// - 取消：DialogResult = false（不改变）。
/// </summary>
public partial class HotKeyCaptureWindow : Window
{
   /// <summary>结果组合键字符串；null 表示取消，"" 表示清除，其它为具体组合。</summary>
    public string? ResultCombo { get; private set; }

   /// <summary>是否允许无修饰键的单键（如位置键 "1"/"A"/"F1"）。默认 false（要求至少一个修饰键）。</summary>
    private readonly bool _allowNoModifier;

    public HotKeyCaptureWindow(string? current, bool allowNoModifier = false)
    {
        _allowNoModifier = allowNoModifier;
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        if (!string.IsNullOrWhiteSpace(current))
        {
            PreviewText.Text = current;
            OkButton.IsEnabled = true;
            HintText.Text = allowNoModifier
                ? "当前位置键：" + current + "（重新按下可修改，或点“清除”）"
                : "当前快捷键：" + current + "（重新按下可修改，或点“清除”）";
        }
        else if (allowNoModifier)
        {
            HintText.Text = "按下要绑定的位置键（如 1 / A / F1）；或点“清除”移除";
        }
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

   // ★ 按住 Alt 时 WPF 把「Alt + 主键」整体报成 e.Key == Key.System，
   //   真正的主键在 e.SystemKey（如 Alt+B → SystemKey=B）。旧实现直接把 Key.System 当作
   //   「单独按下的修饰键」忽略掉，于是 Alt+B / Shift+Alt+B 永远捕获不到（Shift+B 正常）。
        var key = ResolveEffectiveKey(e.Key, e.SystemKey);

   // 忽略单独的修饰键按下（此时还没有“主键”；Alt 单独按下也走 Key.System + SystemKey=Alt）。
        if (IsModifierKey(key))
        {
            e.Handled = true;
            return;
        }

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && !_allowNoModifier)
        {
            PreviewText.Text = "请同时按下 Ctrl / Alt / Shift / Win 之一";
            OkButton.IsEnabled = false;
            e.Handled = true;
            return;
        }

        var combo = BuildCombo(key, mods);
        if (combo is null)
        {
   // 无法映射的键（如部分输入法/多媒体键）不覆盖已捕获结果。
            e.Handled = true;
            return;
        }

        ResultCombo = combo;
        PreviewText.Text = combo;
        OkButton.IsEnabled = true;
        e.Handled = true;
    }

   /// <summary>
   /// 解析真实主键：按住 Alt 时 WPF 报 <see cref="Key.System"/>，主键在 <paramref name="systemKey"/>。
   /// 单独抽出便于离线自测（Alt 组合键修复就是卡在这一步）。
   /// </summary>
    public static Key ResolveEffectiveKey(Key key, Key systemKey)
        => key == Key.System ? systemKey : key;

   /// <summary>
   /// 由「已解析的主键 + 当前修饰键」拼出组合键字符串（如 "Alt+B"、"Shift+Alt+B"）。
   /// 主键名用 <see cref="Keys"/> 枚举名，保证能被 HotkeyParser 回解；返回 null 表示不是可用的主键。
   /// </summary>
    public static string? BuildCombo(Key key, ModifierKeys mods)
    {
        if (IsModifierKey(key))
        {
            return null;
        }

        int vk = System.Windows.Input.KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
        {
            return null;
        }

        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(((Keys)vk).ToString());
        return string.Join("+", parts);
    }

   /// <summary>是否为修饰键本身（不含 Key.System —— 它在上面已解析成真实主键）。</summary>
    private static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or
        Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or
        Key.LWin or Key.RWin or
        Key.System or Key.None or Key.ImeProcessed;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
   // ResultCombo 在 PreviewKeyDown 中已设置；若为 null（未捕获）则视为取消。
        if (string.IsNullOrWhiteSpace(ResultCombo))
        {
            DialogResult = false;
        }
        else
        {
            DialogResult = true;
        }

        Close();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        ResultCombo = string.Empty; // 空字符串 = 清除
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
