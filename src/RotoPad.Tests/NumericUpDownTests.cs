using System;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using RotoPad.App.Controls;
using RotoPad.App.Infrastructure;

// 项目同时启用 WinForms（全局 using System.Windows.Forms），显式别名消除同名歧义
using NumericUpDown = RotoPad.App.Controls.NumericUpDown;
using Binding = System.Windows.Data.Binding;

namespace RotoPad.Tests;

/// <summary>
/// 数字步进输入框（NumericUpDown）回归测试：
/// 最大/最小限制、整数/小数、步进幅度、格式化与双向绑定（Value double ↔ ViewModel int）。
/// </summary>
internal static class NumericUpDownTests
{
    private sealed class IntTarget
    {
        public int Number { get; set; }
    }

    public static void Run()
    {
        Console.WriteLine("数字步进输入框（NumericUpDown）:");

        // ---------- 纯逻辑：解析 / 格式化 ----------
        EngineSmokeTests.Assert("解析：正整数 480 合法", NumericUpDown.TryParseValue("480", NumericInputKind.PositiveInteger, out double v480) && Math.Abs(v480 - 480) < 1e-9);
        EngineSmokeTests.Assert("解析：5a6C 非法", !NumericUpDown.TryParseValue("5a6C", NumericInputKind.PositiveInteger, out _));
        EngineSmokeTests.Assert("解析：空串非法", !NumericUpDown.TryParseValue("   ", NumericInputKind.PositiveInteger, out _));
        EngineSmokeTests.Assert("解析：小数 0.05 合法", NumericUpDown.TryParseValue("0.05", NumericInputKind.PositiveDecimal, out double v005) && Math.Abs(v005 - 0.05) < 1e-9);
        EngineSmokeTests.Assert("解析：负整数 -1 合法", NumericUpDown.TryParseValue("-1", NumericInputKind.Integer, out double vm1) && Math.Abs(vm1 + 1) < 1e-9);

        EngineSmokeTests.AssertEq("格式化：整数", NumericUpDown.FormatValue(500, NumericInputKind.PositiveInteger), "500");
        EngineSmokeTests.AssertEq("格式化：负整数", NumericUpDown.FormatValue(-1, NumericInputKind.Integer), "-1");
        EngineSmokeTests.AssertEq("格式化：小数默认去尾零", NumericUpDown.FormatValue(0.50, NumericInputKind.PositiveDecimal), "0.5");
        EngineSmokeTests.AssertEq("格式化：小数按格式", NumericUpDown.FormatValue(0.5, NumericInputKind.PositiveDecimal, "0.##"), "0.5");
        EngineSmokeTests.AssertEq("格式化：小数 1 显示", NumericUpDown.FormatValue(1.0, NumericInputKind.PositiveDecimal, "0.##"), "1");
        EngineSmokeTests.AssertEq("格式化：超大整数不饱和为 long.MaxValue", NumericUpDown.FormatValue(1e20, NumericInputKind.PositiveInteger), "100000000000000000000");

        // ---------- 纯逻辑：步进保持精度、不越过边界 ----------
        EngineSmokeTests.AssertEq("步进：0.1 + 0.05 无浮点误差", NumericUpDown.StepValue(0.1, 0.05, 0.05, 100, NumericInputKind.PositiveDecimal), 0.15);
        EngineSmokeTests.AssertEq("步进：0.05 + 0.05 = 0.1", NumericUpDown.StepValue(0.05, 0.05, 0.05, 100, NumericInputKind.PositiveDecimal), 0.1);
        EngineSmokeTests.AssertEq("步进：低于下限钳制", NumericUpDown.StepValue(0.05, -0.05, 0.05, 100, NumericInputKind.PositiveDecimal), 0.05);
        EngineSmokeTests.AssertEq("步进：高于上限钳制", NumericUpDown.StepValue(1190, 20, 300, 1200, NumericInputKind.PositiveInteger), 1200);

        // ---------- 控件（STA）：最小/最大、整数/小数、步进幅度、边界禁用 ----------
        Exception? staError = null;
        bool ran = false;
        var sta = new Thread(() =>
        {
            try
            {
                // 轮盘尺寸：300–1200，步进 20，正整数
                var size = new NumericUpDown
                {
                    Minimum = 300, Maximum = 1200, Step = 20, Kind = NumericInputKind.PositiveInteger, Value = 480
                };
                EngineSmokeTests.AssertEq("轮盘尺寸：初值 480", size.Value, 480);
                size.Increase();
                EngineSmokeTests.AssertEq("轮盘尺寸：+20 → 500", size.Value, 500);
                size.Decrease();
                size.Decrease();
                EngineSmokeTests.AssertEq("轮盘尺寸：再减两次 → 460", size.Value, 460);
                size.Value = 1195;
                size.Increase();
                EngineSmokeTests.AssertEq("轮盘尺寸：1195 增加 → 钳制到 1200", size.Value, 1200);
                EngineSmokeTests.Assert("轮盘尺寸：到上限 IsAtMaximum", size.IsAtMaximum);
                size.Increase();
                EngineSmokeTests.AssertEq("轮盘尺寸：上限处继续增加不变", size.Value, 1200);
                size.Value = 100;
                EngineSmokeTests.AssertEq("轮盘尺寸：低于最小被约束到 300", size.Value, 300);
                EngineSmokeTests.Assert("轮盘尺寸：到下限 IsAtMinimum", size.IsAtMinimum);
                size.Value = 480.6;
                EngineSmokeTests.AssertEq("轮盘尺寸：正整数取整（480.6 → 481）", size.Value, 481);
                size.Step = 0;
                EngineSmokeTests.AssertEq("步进：<= 0 归一化为 1", size.Step, 1);

                // 超时取消：1–100000，步进 500
                var timeout = new NumericUpDown
                {
                    Minimum = 1, Maximum = 100000, Step = 500, Kind = NumericInputKind.PositiveInteger, Value = 20000
                };
                timeout.Increase();
                EngineSmokeTests.AssertEq("超时：+500 → 20500", timeout.Value, 20500);
                timeout.Decrease();
                EngineSmokeTests.AssertEq("超时：-500 → 20000", timeout.Value, 20000);
                timeout.Value = 99900;
                timeout.Increase();
                EngineSmokeTests.AssertEq("超时：99900 + 500 → 钳制到 100000", timeout.Value, 100000);

                // 中键呼出面板延迟：50–2000，步进 50
                var hold = new NumericUpDown
                {
                    Minimum = 50, Maximum = 2000, Step = 50, Kind = NumericInputKind.PositiveInteger, Value = 200
                };
                hold.Increase();
                EngineSmokeTests.AssertEq("中键延迟：+50 → 250", hold.Value, 250);
                hold.Value = 1990;
                hold.Increase();
                EngineSmokeTests.AssertEq("中键延迟：1990 + 50 → 2000", hold.Value, 2000);
                hold.Value = 10;
                EngineSmokeTests.AssertEq("中键延迟：低于下限 → 50", hold.Value, 50);

                // 方向容差：1–44，步进 1
                var tol = new NumericUpDown
                {
                    Minimum = 1, Maximum = 44, Step = 1, Kind = NumericInputKind.PositiveInteger, Value = 44
                };
                tol.Increase();
                EngineSmokeTests.AssertEq("方向容差：上限 44 不再增加", tol.Value, 44);
                tol.Value = 100;
                EngineSmokeTests.AssertEq("方向容差：超限归一化到 44", tol.Value, 44);

                // 自动打开序号：整数，下限 -1，步进 1
                var index = new NumericUpDown
                {
                    Minimum = -1, Step = 1, Kind = NumericInputKind.Integer, Value = 0
                };
                index.Decrease();
                EngineSmokeTests.AssertEq("自动打开序号：0 减到 -1", index.Value, -1);
                index.Decrease();
                EngineSmokeTests.AssertEq("自动打开序号：-1 不再减小", index.Value, -1);
                index.Increase();
                EngineSmokeTests.AssertEq("自动打开序号：-1 增到 0", index.Value, 0);

                // 小数：点击间隔 0.05 步进
                var interval = new NumericUpDown
                {
                    Minimum = 0.05, Step = 0.05, Kind = NumericInputKind.PositiveDecimal, FormatString = "0.##", Value = 0.05
                };
                interval.Increase();
                EngineSmokeTests.AssertEq("点击间隔：0.05 + 0.05 → 0.1", interval.Value, 0.1);
                interval.Increase();
                EngineSmokeTests.AssertEq("点击间隔：0.1 + 0.05 → 0.15", interval.Value, 0.15);
                EngineSmokeTests.AssertEq("点击间隔：格式化 0.15", NumericUpDown.FormatValue(interval.Value, interval.Kind, interval.FormatString), "0.15");
                EngineSmokeTests.AssertEq("点击间隔：3 位小数不被格式化截断", NumericUpDown.FormatValue(0.125, interval.Kind, "0.####"), "0.125");

                // 循环单击窗口的循环次数明确限制 1–100000
                var clicker = new RotoPad.App.Modules.AutoClickerWindow(5, 0.1, "左键");
                var countBoxField = typeof(RotoPad.App.Modules.AutoClickerWindow).GetField(
                    "_countBox", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var countBox = (NumericUpDown)countBoxField.GetValue(clicker)!;
                EngineSmokeTests.AssertEq("循环单击次数：Maximum 明确为 100000", countBox.Maximum, 100000d);
                countBox.Value = 500000;
                EngineSmokeTests.AssertEq("循环单击次数：超出 100000 在控件 Value 层被钳制", countBox.Value, 100000d);

                // 未设置下限/上限时不限制
                var free = new NumericUpDown { Kind = NumericInputKind.Integer, Value = -100 };
                free.Decrease();
                EngineSmokeTests.AssertEq("无范围：可继续减小", free.Value, -101);

                // 双向绑定：ViewModel 的 int 属性 ↔ 控件 double Value
                var target = new IntTarget { Number = 200 };
                var bound = new NumericUpDown
                {
                    Minimum = 50, Maximum = 2000, Step = 50, Kind = NumericInputKind.PositiveInteger
                };
                bound.DataContext = target;
                BindingOperations.SetBinding(bound, NumericUpDown.ValueProperty,
                    new Binding(nameof(IntTarget.Number)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                EngineSmokeTests.AssertEq("绑定：ViewModel int → 控件 200", bound.Value, 200);
                bound.Increase();
                EngineSmokeTests.AssertEq("绑定：控件步进 → ViewModel 250", target.Number, 250);
                bound.Value = 500;
                EngineSmokeTests.AssertEq("绑定：控件赋值 → ViewModel 500", target.Number, 500);

                // 带 int.MaxValue Maximum 的 int 绑定：输入阶段直接拦截超 int.MaxValue 的文本，最大合法值可正常写回 int 源
                const NumericInputKind nonNeg = NumericInputKind.NonNegativeInteger;
                EngineSmokeTests.Assert("int 上限输入拦截：允许输入到 int.MaxValue",
                    NumericInput.IsValidAfterInput("214748364", 9, 0, "7", nonNeg, 0, int.MaxValue));
                EngineSmokeTests.Assert("int 上限输入拦截：超过 int.MaxValue 的追加数字被拒绝",
                    !NumericInput.IsValidAfterInput("2147483647", 10, 0, "0", nonNeg, 0, int.MaxValue));

                var intTarget = new IntTarget { Number = 5 };
                var intBounded = new NumericUpDown
                {
                    Minimum = 0, Maximum = int.MaxValue, Kind = NumericInputKind.NonNegativeInteger, DataContext = intTarget
                };
                BindingOperations.SetBinding(intBounded, NumericUpDown.ValueProperty,
                    new Binding(nameof(IntTarget.Number)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                intBounded.SetCurrentValue(NumericUpDown.ValueProperty, (double)int.MaxValue);
                EngineSmokeTests.AssertEq("int 上限绑定：ViewModel int 正常接收 int.MaxValue", intTarget.Number, int.MaxValue);

                // 真实模板 + 内部 TextBox：验证代码格式化后的文本不会在下次步进时被反解析覆盖 Value
                RunTemplateInteractionCases();

                ran = true;
            }
            catch (Exception ex)
            {
                staError = ex;
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        EngineSmokeTests.Assert("控件测试 STA 线程执行完成", ran, staError?.ToString());
        EngineSmokeTests.Assert("控件测试无异常", staError is null, staError?.Message);
    }

    private static void RunTemplateInteractionCases()
    {
        var template = new System.Windows.Controls.ControlTemplate(typeof(NumericUpDown));
        template.VisualTree = new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.TextBox), "PART_TextBox");

        var coarse = new NumericUpDown
        {
            Minimum = 0.05, Step = 0.05, Kind = NumericInputKind.PositiveDecimal,
            FormatString = "0.##", Value = 1, Template = template
        };
        coarse.ApplyTemplate();
        var coarseTb = FindVisualTextBox(coarse);
        EngineSmokeTests.Assert("模板测试：自定义模板内 PART_TextBox 已生成", coarseTb is not null);
        if (coarseTb is null) return;

        coarseTb.Text = "0.125";
        coarseTb.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.TextBox.LostFocusEvent, coarseTb));
        coarse.Increase();
        EngineSmokeTests.AssertEq("步进不反解析格式化文本：0.125 首次 +0.05 为 0.175（而非被 0.13 拉回 0.18）",
            coarse.Value, 0.175);
        coarse.Increase();
        EngineSmokeTests.AssertEq("步进不反解析格式化文本：连续步进继续按精确 Value 累加为 0.225",
            coarse.Value, 0.225);

        var exact = new NumericUpDown
        {
            Minimum = 0.05, Step = 0.05, Kind = NumericInputKind.PositiveDecimal,
            FormatString = "0.####", Value = 1, Template = template
        };
        exact.ApplyTemplate();
        var exactTb = FindVisualTextBox(exact)!;
        exactTb.Text = "0.125";
        exactTb.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.TextBox.LostFocusEvent, exactTb));
        EngineSmokeTests.AssertEq("点击间隔 4 位小数格式：0.125 失焦后文本与 Value 一致", exactTb.Text, "0.125");
        exact.Increase();
        EngineSmokeTests.AssertEq("点击间隔 4 位小数格式：0.125 + 0.05 显示为 0.175", exactTb.Text, "0.175");
    }

    private static System.Windows.Controls.TextBox? FindVisualTextBox(System.Windows.DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.TextBox tb) return tb;
            var nested = FindVisualTextBox(child);
            if (nested is not null) return nested;
        }
        return null;
    }
}
