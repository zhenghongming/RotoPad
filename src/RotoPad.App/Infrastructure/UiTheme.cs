using System;
using System.Runtime.InteropServices;
using System.Windows;
namespace RotoPad.App.Infrastructure;

/// <summary>
/// 弹框界面深浅色调管理。
/// 仅替换 App 资源合并字典索引 0 的语义色板（Themes/LightTheme.xaml ↔ Themes/DarkTheme.xaml），
/// 所有使用 DynamicResource 的控件与窗口即时刷新；动作面板 / 轮盘菜单使用各自的深色主题，不引用这些 Token。
/// </summary>
public static class UiTheme
{
    public const string Light = "light";
    public const string Dark = "dark";

    private static string _current = Dark;

   /// <summary>当前生效的色调（"light" / "dark"）。</summary>
    public static string Current => _current;

   /// <summary>色调切换后触发（参数为新色调）。</summary>
    public static event Action<string>? Changed;

   /// <summary>规范化配置值：默认深色；仅显式 "light" 为浅色，其余（null / 空 / 未知）回退深色。</summary>
    public static string Normalize(string? theme)
        => string.Equals(theme?.Trim(), Light, StringComparison.OrdinalIgnoreCase) ? Light : Dark;

   /// <summary>启动时按配置应用主题（不写日志刷屏，仅在变更时记录）。</summary>
    public static void Initialize(string? theme) => Apply(theme, force: true);

   /// <summary>切换主题。相同主题重复调用默认跳过（force=true 时强制重载字典）。</summary>
    public static void Apply(string? theme, bool force = false)
    {
        string normalized = Normalize(theme);
        if (!force && string.Equals(normalized, _current, StringComparison.Ordinal))
        {
            return;
        }

        var app = System.Windows.Application.Current;
        if (app is null)
        {
            _current = normalized;
            return;
        }

        try
        {
            var dict = new ResourceDictionary
            {
                Source = new Uri(
                    normalized == Dark
                        ? "pack://application:,,,/RotoPad;component/Themes/DarkTheme.xaml"
                        : "pack://application:,,,/RotoPad;component/Themes/LightTheme.xaml",
                    UriKind.Absolute)
            };

            var merged = app.Resources.MergedDictionaries;
            if (merged.Count > 0)
            {
                merged[0] = dict;
            }
            else
            {
                merged.Add(dict);
            }

            _current = normalized;
            Logger.Info($"界面色调已切换：{normalized}");
            Changed?.Invoke(normalized);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"切换界面色调失败：{normalized}");
        }
    }

   /// <summary>
   /// 给未显式设置主题底色的普通弹框套用默认背景 / 文字色（DynamicResource，随主题即时更新）。
   /// 主窗口（设置 / 分组管理 / 组合编辑器）有自绘卡片底色，不调用本方法、直接引用语义 Token。
   /// </summary>
    public static void Enable(Window window)
    {
        if (window is null)
        {
            return;
        }

        window.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextPrimaryBrush");

   // 无边框自绘圆角窗（含 AppDialogWindowStyle）由模板自己铺 BgAppBrush，不能覆盖 Window.Background
   // （覆盖成实色后透明圆角会变成直角方块）；只有系统标准边框弹框需要同步背景与 DWM 标题栏主题。
        if (window.WindowStyle != WindowStyle.None)
        {
            window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "BgAppBrush");
            window.SourceInitialized += (_, _) => ApplySystemTitleBarTheme(window);
            Action<string> onThemeChanged = _ => ApplySystemTitleBarTheme(window);
            Changed += onThemeChanged;
            window.Closed += (_, _) => Changed -= onThemeChanged;
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static void ApplySystemTitleBarTheme(Window window)
    {
        try
        {
   // 自绘无边框圆角窗（设置 / 分组管理 / 组合编辑器）没有系统标题栏，跳过
            if (window.WindowStyle == WindowStyle.None)
            {
                return;
            }

            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int dark = string.Equals(_current, Dark, StringComparison.Ordinal) ? 1 : 0;
   // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE（Win10 20H1+ / Win11）；19 为旧版同义属性
            if (DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
            }
        }
        catch
        {
   // 非 Windows / 老系统不支持时忽略，保持系统默认标题栏
        }
    }
}
