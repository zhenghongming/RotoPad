using System;
using RotoPad.App.Infrastructure;
using RotoPad.Core.Models;

namespace RotoPad.Tests;

/// <summary>
/// 轮盘尺寸与超时范围回归：硬上限（尺寸 300–1200、超时 1–100000）与按屏幕工作区自适应缩小。
/// </summary>
internal static class RadialConfigBoundsTests
{
    public static void Run()
    {
        Console.WriteLine("轮盘尺寸与超时范围（RadialMenuConfig）:");

        // 尺寸硬范围 300–1200
        EngineSmokeTests.AssertEq("轮盘尺寸：低于 300 钳制到 300", RadialMenuConfig.ClampRingSize(100), 300);
        EngineSmokeTests.AssertEq("轮盘尺寸：940 保持", RadialMenuConfig.ClampRingSize(940), 940);
        EngineSmokeTests.AssertEq("轮盘尺寸：超过 1200 钳制到 1200", RadialMenuConfig.ClampRingSize(1500), 1200);
        EngineSmokeTests.AssertEq("轮盘尺寸：小数取整", RadialMenuConfig.ClampRingSize(480.6), 481);
        EngineSmokeTests.AssertEq("轮盘尺寸：NaN 回退默认 480", RadialMenuConfig.ClampRingSize(double.NaN), 480);

        // 超时上限 100000
        EngineSmokeTests.AssertEq("超时：20000 保持", RadialMenuConfig.ClampTimeoutMs(20000), 20000);
        EngineSmokeTests.AssertEq("超时：超过 100000 钳制到 100000", RadialMenuConfig.ClampTimeoutMs(200000), 100000);
        EngineSmokeTests.AssertEq("超时：<=0 回退默认 20000", RadialMenuConfig.ClampTimeoutMs(0), 20000);
        EngineSmokeTests.AssertEq("超时：<=0 且指定 fallback 3000", RadialMenuConfig.ClampTimeoutMs(-5, 3000), 3000);

        // 屏幕适配：当前主机主屏 1920x1080、工作区 1920x1040 DIP（100%）
        EngineSmokeTests.AssertEq("屏幕适配：1920x1040 开第三圈上限 928",
            RadialMenuConfig.ComputeMaxRingSizeForScreen(1920, 1040, true), 928);
        EngineSmokeTests.AssertEq("屏幕适配：1920x1040 关第三圈上限 835",
            RadialMenuConfig.ComputeMaxRingSizeForScreen(1920, 1040, false), 835);
        EngineSmokeTests.AssertEq("屏幕适配：1920x1160 副屏开第三圈上限 1037",
            RadialMenuConfig.ComputeMaxRingSizeForScreen(1920, 1160, true), 1037);
        EngineSmokeTests.AssertEq("屏幕适配：4K 工作区也不超过 1200",
            RadialMenuConfig.ComputeMaxRingSizeForScreen(3840, 2120, true), 1200);
        EngineSmokeTests.AssertEq("屏幕适配：极小屏幕保持下限 300",
            RadialMenuConfig.ComputeMaxRingSizeForScreen(320, 240, true), 300);
        EngineSmokeTests.AssertEq("屏幕适配：150% 缩放（1280x693 DIP）开第三圈上限 615",
            RadialMenuConfig.ComputeMaxRingSizeForScreen(1280, 693, true), 615);

        // 输入框接入范围
        const NumericInputKind pos = NumericInputKind.PositiveInteger;
        EngineSmokeTests.Assert("输入范围：轮盘尺寸 120→1200 合法",
            NumericInput.IsValidAfterInput("120", 3, 0, "0", pos, 300, 1200));
        EngineSmokeTests.Assert("输入范围：轮盘尺寸 120→1201 被拦截",
            !NumericInput.IsValidAfterInput("120", 3, 0, "1", pos, 300, 1200));
        EngineSmokeTests.Assert("输入范围：超时 10000→100000 合法",
            NumericInput.IsValidAfterInput("10000", 5, 0, "0", pos, 1, 100000));
        EngineSmokeTests.Assert("输入范围：超时 100000→1000000 被拦截",
            !NumericInput.IsValidAfterInput("100000", 6, 0, "0", pos, 1, 100000));
    }
}
