using System.Windows;

namespace RotoPad.App.Views;

/// <summary>简单选择对话框：显示选项列表，返回选中索引。</summary>
public partial class SimpleSelectDialog : Window
{
    public int SelectedIndex { get; private set; } = -1;

    public SimpleSelectDialog(string prompt, string[] options)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.UiTheme.Enable(this);   // 统一弹框主题底色/文字色（深浅随主题）
        PromptText.Text = prompt;
        OptionsList.ItemsSource = options;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (OptionsList.SelectedIndex >= 0)
        {
            SelectedIndex = OptionsList.SelectedIndex;
            DialogResult = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
