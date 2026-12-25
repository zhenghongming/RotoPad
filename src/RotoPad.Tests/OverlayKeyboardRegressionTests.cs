using System;
using System.Threading;
using System.Windows.Input;
using System.Windows;
using RotoPad.App.Views;

namespace RotoPad.Tests;

/// <summary>
/// 浮层非激活键盘路由复用的窗口入口回归：Esc 与数字选择在 STA 线程构造窗口后可直接调用。
/// 全局 WH_KEYBOARD_LL 的系统输入路径由桌面冒烟验证，不用伪造窗口输入替代。
/// </summary>
public static class OverlayKeyboardRegressionTests
{
    public static void Run()
    {
        Console.WriteLine("浮层键盘入口回归:");
        RunOnSta("RadialMenuWindow", () =>
        {
            var win = new RadialMenuWindow();
            try
            {
                EngineSmokeTests.Assert("轮盘：无关按键放行", !win.HandleOverlayKey(Key.A));
                EngineSmokeTests.Assert("轮盘：非手势模式数字键命中", win.HandleOverlayKey(Key.D1));
                EngineSmokeTests.Assert("轮盘：Esc 命中", win.HandleOverlayKey(Key.Escape));
            }
            finally
            {
                win.Close();
            }
        });

        RunOnSta("QuickPanelWindow", () =>
        {
            var win = new QuickPanelWindow();
            try
            {
                EngineSmokeTests.Assert("面板：无关按键放行", !win.HandleOverlayKey(Key.A));
                EngineSmokeTests.Assert("面板：Esc 命中", win.HandleOverlayKey(Key.Escape));
            }
            finally
            {
                win.Close();
            }
        });

        var cameraPoint = RadialMenuWindow.ComputeDirectionCanvasPoint(825.6, 412.8, 432.0, 30, 0);
        EngineSmokeTests.Assert("TiltedHolo 手势回退以相机中心为基准",
            Math.Abs(cameraPoint.X - 442.8) < 0.01 && Math.Abs(cameraPoint.Y - 432.0) < 0.01);
        var flatPoint = RadialMenuWindow.ComputeDirectionCanvasPoint(825.6, null, null, 30, 0);
        EngineSmokeTests.Assert("平面轮盘手势回退仍以画布中心为基准",
            Math.Abs(flatPoint.X - 442.8) < 0.01 && Math.Abs(flatPoint.Y - 412.8) < 0.01);
    }

    private static void RunOnSta(string name, Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        bool finished = thread.Join(8000);
        EngineSmokeTests.Assert($"{name}：STA 构造与键处理完成",
            finished && error is null,
            !finished ? "timeout" : error is null ? "" : error.GetType().Name + ": " + error.Message);
    }
}
