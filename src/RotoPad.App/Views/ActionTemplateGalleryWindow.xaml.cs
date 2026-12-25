using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RotoPad.Core.Models;
using RotoPad.Core.ViewModels;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;

namespace RotoPad.App.Views;

/// <summary>
/// 示例动作库窗口：左侧分类 + 搜索，右侧可一键添加的预置动作卡片。
/// 添加通过 ViewModel 的 TemplateAddRequested 事件回传给宿主（分组管理窗口）执行克隆与落盘。
/// </summary>
public partial class ActionTemplateGalleryWindow : Window
{
    private readonly ActionTemplateGalleryViewModel _vm;

    public ActionTemplateGalleryWindow(ActionTemplateGalleryViewModel vm)
    {
        InitializeComponent();
        RotoPad.App.Infrastructure.RoundedWindowHelper.Enable(this, TitleBar, FrameBorder, TitleMinBtn, TitleMaxBtn, TitleCloseBtn, allowMaximize: true);
        _vm = vm;
        DataContext = _vm;

   // 初始化分类列表（Categories 已含“全部”在最前）
        CategoryList.ItemsSource = _vm.Categories;
        CategoryList.SelectedItem = _vm.SelectedCategory;

   // 目标分组下拉
        TargetGroupCombo.ItemsSource = _vm.TargetGroups;
        TargetGroupCombo.DisplayMemberPath = nameof(ActionTemplateGalleryViewModel.GroupTarget.DisplayName);
        TargetGroupCombo.SelectedItem = _vm.SelectedTargetGroup;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            _vm.SearchText = tb.Text;
        }
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoryList.SelectedItem is string cat)
        {
            _vm.SelectedCategory = cat;
        }
    }

    private void TargetGroupCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TargetGroupCombo.SelectedItem is ActionTemplateGalleryViewModel.GroupTarget g)
        {
            _vm.SelectedTargetGroup = g;
        }
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BuiltinTemplate t })
        {
            _vm.RequestAdd(t);
        }
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
   // 双击卡片添加（避免与按钮“添加”重复：仅 MouseButtonState.Pressed 且点击次数==2）
        if (e.ClickCount == 2 && sender is FrameworkElement { Tag: BuiltinTemplate t })
        {
            _vm.RequestAdd(t);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
