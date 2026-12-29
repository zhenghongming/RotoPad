using System;
using System.Threading;
using System.Windows;
using RotoPad.App.Services;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

internal static class FloatingGeometryTests
{
    public static void Run()
    {
        Console.WriteLine("悬浮按钮几何回归:");

        // 组 A(根) + B(左) 先位于 C 上方；A 吸附到 C 右侧时，B 会落到 C 的矩形上。
        var group = new[]
        {
            new Rect(336, 246, 48, 48), // A 根
            new Rect(284, 246, 48, 48)  // B 成员：A 左侧 52
        };
        var target = new[] { new Rect(336, 246, 48, 48) };
        EngineSmokeTests.Assert("整组吸附：组成员与目标重叠会被拒绝",
            FloatingButtonManager.AnyMovedRectOverlaps(group, 52, 0, target));
        EngineSmokeTests.Assert("整组吸附：下方无碰撞槽位允许放置",
            !FloatingButtonManager.AnyMovedRectOverlaps(group, 0, 52, target));

        // 同一列已有原行按钮时，沿列下移到下一个 48+4 槽位。
        var wa = new Rect(0, 0, 1920, 1040);
        var spot = RotoPad.App.App.FindFreeMenuColumnSpotCore(438, 196, wa, 48, 52,
            rect => rect.Top >= 220);
        EngineSmokeTests.Assert("右键悬浮：同列避让到下一个空槽位",
            spot.HasValue && Math.Abs(spot.Value.X - 438) < 0.01
            && Math.Abs(spot.Value.Y - 248) < 0.01);

        // 标签显隐改变按钮窗口尺寸后，组内贴靠锚定偏移应按新尺寸重算（避免重叠/支持可逆收紧）。
        var below = FloatingButtonManager.NormalizeSnapOffset(0, 52, 48, 66, 48, 48);
        EngineSmokeTests.Assert("锚定归一化：父项下方随父项高度下移",
            Math.Abs(below.Dx) < 1e-6 && Math.Abs(below.Dy - 70) < 1e-6);
        var above = FloatingButtonManager.NormalizeSnapOffset(0, -52, 48, 48, 100, 66);
        EngineSmokeTests.Assert("锚定归一化：父项上方随子项高度上移",
            Math.Abs(above.Dx + 26) < 1e-6 && Math.Abs(above.Dy + 70) < 1e-6);
        var belowWide = FloatingButtonManager.NormalizeSnapOffset(0, 52, 110, 68, 48, 48);
        EngineSmokeTests.Assert("锚定归一化：上下贴靠按按钮中心对齐（父宽子窄时居中）",
            Math.Abs(belowWide.Dx - 31) < 1e-6 && Math.Abs(belowWide.Dy - 72) < 1e-6);
        var right = FloatingButtonManager.NormalizeSnapOffset(52, 0, 100, 48, 48, 48);
        EngineSmokeTests.Assert("锚定归一化：父项右侧随父项宽度右移",
            Math.Abs(right.Dx - 104) < 1e-6 && Math.Abs(right.Dy) < 1e-6);
        var left = FloatingButtonManager.NormalizeSnapOffset(-52, 0, 48, 48, 120, 48);
        EngineSmokeTests.Assert("锚定归一化：父项左侧随子项宽度左移",
            Math.Abs(left.Dx + 124) < 1e-6 && Math.Abs(left.Dy) < 1e-6);
        var diagonal = FloatingButtonManager.NormalizeSnapOffset(52, 52, 100, 100, 48, 48);
        EngineSmokeTests.Assert("锚定归一化：斜向偏移保持不变",
            Math.Abs(diagonal.Dx - 52) < 1e-6 && Math.Abs(diagonal.Dy - 52) < 1e-6);

        // 全局钩子的延迟兜底必须能区分布次拖拽。
        RunOnSta("拖拽 session", () =>
        {
            using var manager = new FloatingButtonManager(new AppConfig(), new FloatingButtonAppHooks());
            var item = new FloatingButtonItem();
            manager.BeginDrag(item);
            long first = manager.DragSession;
            manager.CancelDrag();
            manager.BeginDrag(item);
            EngineSmokeTests.Assert("拖拽 session 每次按下递增", manager.DragSession == first + 1);
            manager.CancelDrag();
        });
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
        bool finished = thread.Join(5000);
        EngineSmokeTests.Assert(name + "：STA 执行完成",
            finished && error is null,
            !finished ? "timeout" : error is null ? "" : error.GetType().Name + ": " + error.Message);
    }
}
