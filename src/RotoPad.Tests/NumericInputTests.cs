using System;
using RotoPad.App.Infrastructure;
using TextBox = System.Windows.Controls.TextBox;

namespace RotoPad.Tests;

/// <summary>
/// 数字输入框过滤规则（NumericInput）回归测试。
/// 背景：设置页「轮盘菜单 / 手势操作」的数字输入框曾能输入 "5a6C"、"200ab0"、"3a0"、"1a4"，
/// 保存时 TryParse 失败被静默忽略，用户以为改了实际没生效。
/// </summary>
internal static class NumericInputTests
{
    public static void Run()
    {
        Console.WriteLine("数字输入框过滤（NumericInput）:");

        // ---------- 正整数（轮盘尺寸 / 超时 / 容差 / 最小移动 / 中键延迟 / 备份份数） ----------
        EngineSmokeTests.Assert("正整数：480 合法", NumericInput.IsValidText("480", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：5a6C 非法", !NumericInput.IsValidText("5a6C", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：200ab0 非法", !NumericInput.IsValidText("200ab0", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：3a0 非法", !NumericInput.IsValidText("3a0", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：1a4 非法", !NumericInput.IsValidText("1a4", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：0 非法", !NumericInput.IsValidText("0", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：前导 0 非法（05）", !NumericInput.IsValidText("05", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：负数非法", !NumericInput.IsValidText("-1", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：小数非法", !NumericInput.IsValidText("1.5", NumericInputKind.PositiveInteger));
        EngineSmokeTests.Assert("正整数：空串允许（编辑中可暂时清空）", NumericInput.IsValidText("", NumericInputKind.PositiveInteger));

        // ---------- 非负整数（步骤延迟 ms / 自动运行与事件触发延时秒 / Cron 数值） ----------
        EngineSmokeTests.Assert("非负整数：0 合法", NumericInput.IsValidText("0", NumericInputKind.NonNegativeInteger));
        EngineSmokeTests.Assert("非负整数：3000 合法", NumericInput.IsValidText("3000", NumericInputKind.NonNegativeInteger));
        EngineSmokeTests.Assert("非负整数：3a0 非法", !NumericInput.IsValidText("3a0", NumericInputKind.NonNegativeInteger));
        EngineSmokeTests.Assert("非负整数：负号非法", !NumericInput.IsValidText("-1", NumericInputKind.NonNegativeInteger));
        EngineSmokeTests.Assert("非负整数：空格非法", !NumericInput.IsValidText(" 1", NumericInputKind.NonNegativeInteger));

        // ---------- 整数（文件夹列表自动打开序号：-1 表示不自动打开） ----------
        EngineSmokeTests.Assert("整数：-1 合法", NumericInput.IsValidText("-1", NumericInputKind.Integer));
        EngineSmokeTests.Assert("整数：0 合法", NumericInput.IsValidText("0", NumericInputKind.Integer));
        EngineSmokeTests.Assert("整数：单独负号作为中间态合法", NumericInput.IsValidText("-", NumericInputKind.Integer));
        EngineSmokeTests.Assert("整数：--1 非法", !NumericInput.IsValidText("--1", NumericInputKind.Integer));
        EngineSmokeTests.Assert("整数：3a0 非法", !NumericInput.IsValidText("3a0", NumericInputKind.Integer));

        // ---------- 正小数（自动点击间隔秒） ----------
        EngineSmokeTests.Assert("正小数：0.05 合法", NumericInput.IsValidText("0.05", NumericInputKind.PositiveDecimal));
        EngineSmokeTests.Assert("正小数：2 合法", NumericInput.IsValidText("2", NumericInputKind.PositiveDecimal));
        EngineSmokeTests.Assert("正小数：2. 作为输入中间态合法", NumericInput.IsValidText("2.", NumericInputKind.PositiveDecimal));
        EngineSmokeTests.Assert("正小数：1.2.3 非法", !NumericInput.IsValidText("1.2.3", NumericInputKind.PositiveDecimal));
        EngineSmokeTests.Assert("正小数：负号非法", !NumericInput.IsValidText("-0.5", NumericInputKind.PositiveDecimal));
        EngineSmokeTests.Assert("正小数：1a4 非法", !NumericInput.IsValidText("1a4", NumericInputKind.PositiveDecimal));
        EngineSmokeTests.Assert("正小数：单独小数点非法", !NumericInput.IsValidText(".", NumericInputKind.PositiveDecimal));

        // ---------- 一般小数（自定义表单数字字段，可负/可小数） ----------
        EngineSmokeTests.Assert("一般小数：-12.5 合法", NumericInput.IsValidText("-12.5", NumericInputKind.Decimal));
        EngineSmokeTests.Assert("一般小数：1e5 非法（不接受科学计数法）", !NumericInput.IsValidText("1e5", NumericInputKind.Decimal));
        EngineSmokeTests.Assert("一般小数：1a4 非法", !NumericInput.IsValidText("1a4", NumericInputKind.Decimal));

        // ---------- 选区插入校验（模拟按键输入后的候选文本） ----------
        const NumericInputKind pos = NumericInputKind.PositiveInteger;
        EngineSmokeTests.Assert("按键：全选 480 后输入 5 合法",
            NumericInput.IsValidAfterInput("480", 0, 3, "5", pos));
        EngineSmokeTests.Assert("按键：全选 480 后输入 0 非法（正整数不接受 0）",
            !NumericInput.IsValidAfterInput("480", 0, 3, "0", pos));
        EngineSmokeTests.Assert("按键：全选 480 后输入字母 a 非法",
            !NumericInput.IsValidAfterInput("480", 0, 3, "a", pos));

        EngineSmokeTests.Assert("按键：光标在最前输入 0 非法（前导 0）",
            !NumericInput.IsValidAfterInput("480", 0, 0, "0", pos));
        EngineSmokeTests.Assert("按键：光标在最前输入 9 合法（9480）",
            NumericInput.IsValidAfterInput("480", 0, 0, "9", pos));

        EngineSmokeTests.Assert("按键：光标在末尾输入 0 合法（4800）",
            NumericInput.IsValidAfterInput("480", 3, 0, "0", pos));
        EngineSmokeTests.Assert("按键：光标在末尾输入字母 C 非法",
            !NumericInput.IsValidAfterInput("480", 3, 0, "C", pos));

        // ---------- 范围约束：输入阶段拦截超上限（方向容差 1–44） ----------
        EngineSmokeTests.Assert("范围：容差 44 合法",
            NumericInput.IsValidAfterInput("4", 1, 0, "4", pos, 1, 44));
        EngineSmokeTests.Assert("范围：容差 4→45 被拦截",
            !NumericInput.IsValidAfterInput("4", 1, 0, "5", pos, 1, 44));
        EngineSmokeTests.Assert("范围：容差 44→440 被拦截",
            !NumericInput.IsValidAfterInput("44", 2, 0, "0", pos, 1, 44));
        EngineSmokeTests.Assert("范围：容差 440124 粘贴被拦截",
            !NumericInput.IsValidAfterInput("", 0, 0, "440124", pos, 1, 44));
        EngineSmokeTests.Assert("范围：容差 全选后输入 5 合法",
            NumericInput.IsValidAfterInput("44", 0, 2, "5", pos, 1, 44));
        EngineSmokeTests.Assert("范围：容差 4→40 合法",
            NumericInput.IsValidAfterInput("4", 1, 0, "0", pos, 1, 44));

        // ---------- 范围约束：中键延迟 50–2000 ----------
        EngineSmokeTests.Assert("范围：延迟 200→2000 合法",
            NumericInput.IsValidAfterInput("200", 3, 0, "0", pos, 50, 2000));
        EngineSmokeTests.Assert("范围：延迟 2000→20000 被拦截",
            !NumericInput.IsValidAfterInput("2000", 4, 0, "0", pos, 50, 2000));
        EngineSmokeTests.Assert("范围：延迟前缀 4 允许（下限为正数时允许逐位输入前缀）",
            NumericInput.IsValidAfterInput("", 0, 0, "4", pos, 50, 2000));

        // ---------- 范围约束：整数下限 -1（自动打开序号） ----------
        EngineSmokeTests.Assert("范围：AutoRunIndex -1 合法",
            NumericInput.IsValidAfterInput("-", 1, 0, "1", NumericInputKind.Integer, -1, double.NaN));
        EngineSmokeTests.Assert("范围：AutoRunIndex -2 被拦截",
            !NumericInput.IsValidAfterInput("-", 1, 0, "2", NumericInputKind.Integer, -1, double.NaN));

        // ---------- 附加属性挂载与失焦归一化（WPF 控件必须在 STA 线程创建） ----------
        Exception? staError = null;
        bool allowDropDisabled = false;
        NumericInputKind readBack = NumericInputKind.None;
        NumericInputKind readBackReset = NumericInputKind.PositiveInteger;
        string clampedTol = "";
        string clampedSize = "";
        string clampedDelay = "";
        string clampedInterval = "";
        string keptEmpty = "";
        string restoredInvalid = "";
        string normalizedLeadingZero = "";
        string normalizedHugeInt = "";
        var sta = new System.Threading.Thread(() =>
        {
            try
            {
                var tb = new TextBox();
                NumericInput.SetKind(tb, NumericInputKind.PositiveInteger);
                readBack = NumericInput.GetKind(tb);
                allowDropDisabled = !tb.AllowDrop;
                NumericInput.SetKind(tb, NumericInputKind.None);
                readBackReset = NumericInput.GetKind(tb);

                // 越上限：程序化/旧配置写入 440124 → 失焦归一化钳制到 44
                var tolBox = new TextBox();
                NumericInput.SetKind(tolBox, NumericInputKind.PositiveInteger);
                NumericInput.SetMin(tolBox, 1);
                NumericInput.SetMax(tolBox, 44);
                tolBox.Text = "440124";
                NumericInput.Normalize(tolBox);
                clampedTol = tolBox.Text;

                // 低于下限：轮盘尺寸最小 300
                var sizeBox = new TextBox();
                NumericInput.SetKind(sizeBox, NumericInputKind.PositiveInteger);
                NumericInput.SetMin(sizeBox, 300);
                sizeBox.Text = "100";
                NumericInput.Normalize(sizeBox);
                clampedSize = sizeBox.Text;

                // 低于下限：中键延迟最小 50
                var delayBox = new TextBox();
                NumericInput.SetKind(delayBox, NumericInputKind.PositiveInteger);
                NumericInput.SetMin(delayBox, 50);
                NumericInput.SetMax(delayBox, 2000);
                delayBox.Text = "45";
                NumericInput.Normalize(delayBox);
                clampedDelay = delayBox.Text;

                // 小数下限：自动点击间隔最小 0.05
                var intervalBox = new TextBox();
                NumericInput.SetKind(intervalBox, NumericInputKind.PositiveDecimal);
                NumericInput.SetMin(intervalBox, 0.05);
                intervalBox.Text = "0";
                NumericInput.Normalize(intervalBox);
                clampedInterval = intervalBox.Text;

                // 可选字段允许留空（如 Cron 步长）
                var stepBox = new TextBox();
                NumericInput.SetKind(stepBox, NumericInputKind.NonNegativeInteger);
                NumericInput.SetMin(stepBox, 1);
                stepBox.Text = "";
                NumericInput.Normalize(stepBox);
                keptEmpty = stepBox.Text;

                // 半截内容恢复为上一次合法值
                var restoreBox = new TextBox();
                restoreBox.Text = "12";
                NumericInput.SetKind(restoreBox, NumericInputKind.PositiveInteger);
                NumericInput.SetMax(restoreBox, 44);
                restoreBox.Text = "-";
                NumericInput.Normalize(restoreBox);
                restoredInvalid = restoreBox.Text;

                // 整数去前导 0
                var zeroBox = new TextBox();
                NumericInput.SetKind(zeroBox, NumericInputKind.NonNegativeInteger);
                zeroBox.Text = "05";
                NumericInput.Normalize(zeroBox);
                normalizedLeadingZero = zeroBox.Text;

                // 超大整数（无 Max 时）格式化不应经 long 转换饱和成 long.MaxValue
                var hugeIntBox = new TextBox();
                NumericInput.SetKind(hugeIntBox, NumericInputKind.NonNegativeInteger);
                hugeIntBox.Text = "100000000000000000000";
                NumericInput.Normalize(hugeIntBox);
                normalizedHugeInt = hugeIntBox.Text;
            }
            catch (Exception ex)
            {
                staError = ex;
            }
        });
        sta.SetApartmentState(System.Threading.ApartmentState.STA);
        sta.Start();
        sta.Join();

        EngineSmokeTests.Assert("附加属性：STA 线程挂载不抛异常", staError is null, staError?.Message);
        EngineSmokeTests.AssertEq("附加属性：Kind 可读回", readBack, NumericInputKind.PositiveInteger);
        EngineSmokeTests.Assert("附加属性：挂载后禁用拖放", allowDropDisabled);
        EngineSmokeTests.AssertEq("附加属性：可重置为 None", readBackReset, NumericInputKind.None);

        EngineSmokeTests.AssertEq("归一化：容差 440124 钳制到 44", clampedTol, "44");
        EngineSmokeTests.AssertEq("归一化：轮盘尺寸 100 钳制到 300", clampedSize, "300");
        EngineSmokeTests.AssertEq("归一化：中键延迟 45 钳制到 50", clampedDelay, "50");
        EngineSmokeTests.AssertEq("归一化：点击间隔 0 钳制到 0.05", clampedInterval, "0.05");
        EngineSmokeTests.AssertEq("归一化：可选项留空保持为空", keptEmpty, "");
        EngineSmokeTests.AssertEq("归一化：半截内容恢复上次合法值 12", restoredInvalid, "12");
        EngineSmokeTests.AssertEq("归一化：前导 0 归一为 5", normalizedLeadingZero, "5");
        EngineSmokeTests.AssertEq("归一化：超大整数不饱和为 long.MaxValue", normalizedHugeInt, "100000000000000000000");
    }
}
