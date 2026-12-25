using System.Collections.Generic;
using RotoPad.Core.Engine;

namespace RotoPad.Tests;

/// <summary>
/// 的「剪贴板变化 / 前台窗口变化」事件源，其触发时会向
/// <see cref="EventContext.Output"/> 写入 <c>format</c> / <c>processName</c> / <c>windowTitle</c> 等键。
/// 这些键的条件匹配与参数插值由 <see cref="TriggerMatcher"/>（通用字典匹配）完成，本测试验证
/// 该链路离线可用（无需真实桌面 / Win32 钩子）：多值匹配、去 .exe、正则、缺失键、插值。
/// </summary>
public static class EventSourceTests
{
    public static void Run()
    {
   // ---- 前台窗口变化：processName / windowTitle 条件过滤 ----
        var fg = new Dictionary<string, object?>
        {
            ["processName"] = "notepad",
            ["windowTitle"] = "无标题 - 记事本",
            ["hwnd"] = "12345"
        };

        EngineSmokeTests.Assert("前台窗口：processName 多值任一匹配",
            TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["processName"] = "notepad;chrome" }, fg));

        EngineSmokeTests.Assert("前台窗口：processName 带 .exe 等价匹配",
            TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["processName"] = "notepad.exe" }, fg));

        EngineSmokeTests.Assert("前台窗口：processName 不匹配 → false",
            !TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["processName"] = "explorer" }, fg));

        EngineSmokeTests.Assert("前台窗口：windowTitle 正则匹配",
            TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["windowTitle"] = "regex:记事本" }, fg));

        EngineSmokeTests.Assert("前台窗口：缺失条件键 → false",
            !TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["processName"] = "notepad" },
                new Dictionary<string, object?> { ["windowTitle"] = "x" }));

   // ---- 剪贴板变化：format 条件过滤 ----
        var clip = new Dictionary<string, object?> { ["format"] = "Text", ["text"] = "hello" };

        EngineSmokeTests.Assert("剪贴板：format==Text 匹配",
            TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["format"] = "Text" }, clip));

        EngineSmokeTests.Assert("剪贴板：format==Files 不匹配",
            !TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["format"] = "Files" }, clip));

   // 条件值容错：用户误把字段名一起写进值（如 "format=Text"）时，应自动剥离前缀按 "Text" 匹配。
        EngineSmokeTests.Assert("剪贴板：条件值误写 format=Text 仍匹配（容错剥离前缀）",
            TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["format"] = "format=Text" }, clip));

        EngineSmokeTests.Assert("剪贴板：条件值误写 format:Text 仍匹配（容错剥离前缀）",
            TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["format"] = "format:Text" }, clip));

   // 剪贴板源注入 processName（拥有剪贴板的进程名，不含 .exe），可按来源程序过滤。
        var clipWithProc = new Dictionary<string, object?>
            { ["format"] = "Text", ["text"] = "hello", ["processName"] = "EverEdit" };

        EngineSmokeTests.Assert("剪贴板：processName 匹配（来自剪贴板拥有者）",
            TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["format"] = "Text", ["processName"] = "EverEdit" }, clipWithProc));

        EngineSmokeTests.Assert("剪贴板：processName 不匹配 → false",
            !TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["format"] = "Text", ["processName"] = "Notepad" }, clipWithProc));

        EngineSmokeTests.Assert("剪贴板：processName 带 .exe 等价匹配",
            TriggerMatcher.MatchConditions(
                new Dictionary<string, string> { ["format"] = "Text", ["processName"] = "EverEdit.exe" }, clipWithProc));

   // ---- 参数插值（用事件输出键构造传给目标动作的参数）----
        string? interpolated = TriggerMatcher.Interpolate(
            "前台切换到 {windowTitle}（{processName}）", fg);
        EngineSmokeTests.AssertEq("参数插值：组合键替换",
            interpolated, "前台切换到 无标题 - 记事本（notepad）");
    }
}
