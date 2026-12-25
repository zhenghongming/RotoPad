using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Views;

/// <summary>通用单行文本输入对话框（用于新建/重命名分组）。</summary>
public partial class InputBoxWindow : Window
{
    public string? ResultText { get; private set; }

    public InputBoxWindow(string prompt, string? defaultValue = null, bool allowEmpty = false)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        Icon = AppIcon.WpfIcon;
        PromptText.Text = prompt;
        InputBox.Text = defaultValue ?? string.Empty;
        InputBox.Focus();
        InputBox.SelectAll();

   // 回车键确认（与点击"确定"按钮等效）
        InputBox.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter && OkButton.IsEnabled)
            {
                OkButton_Click(OkButton, new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                ke.Handled = true;
            }
        };

   // allowEmpty=false 时，空输入禁用"确定"
        bool IsValid() => allowEmpty || !string.IsNullOrWhiteSpace(InputBox.Text);
        OkButton.IsEnabled = IsValid();
    }

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        OkButton.IsEnabled = !string.IsNullOrWhiteSpace(InputBox.Text);
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputBox.Text)) return;
        ResultText = InputBox.Text.Trim();
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
