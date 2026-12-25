using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using RotoPad.Core.Engine;
using RotoPad.Core.Models;
using RotoPad.Core.Text;

namespace RotoPad.Tests;

/// <summary>
/// 扩展组合动作模块的离线测试（鼠标 / 系统路径 / 前台进程 / 图片Base64 / 文本处理 / 剪贴板）：
/// 1) TextProcessOps 纯逻辑直接断言（真实 Core 代码覆盖）。
/// 2) 各模块的参数/输出契约经 ComboEngine 管线验证（Windows 依赖模块用行为一致的离线假模块）。
/// Tests 工程仅引用 Core + Storage，故 App 层模块不可直接引用，这里用镜像契约的假模块守护「参数名/输出键」一致。
/// </summary>
public static class FeatureModulesTests
{
    public static void Run()
    {
        Console.WriteLine("FeatureModules ():");
        TextProcessOpsTests();
        KeyNameResolverTests();
        PipelineTests();
    }

   // ---------------- 1) TextProcessOps 纯逻辑直接断言 ----------------
    private static void TextProcessOpsTests()
    {
        Console.WriteLine("  TextProcessOps 直接断言:");
        static void A<T>(string name, T actual, T expected) => EngineSmokeTests.AssertEq(name, actual, expected);

        A("ToUpper", TextProcessOps.ToUpper("abc"), "ABC");
        A("ToLower", TextProcessOps.ToLower("ABC"), "abc");
        A("Reverse", TextProcessOps.Reverse("hello"), "olleh");
        A("Reverse 空串", TextProcessOps.Reverse(""), "");
        A("Trim all", TextProcessOps.Trim("  x  ", "all"), "x");
        A("Trim start", TextProcessOps.Trim("  x  ", "start"), "x  ");
        A("Trim end", TextProcessOps.Trim("  x  ", "end"), "  x");
        A("Substring", TextProcessOps.Substring("hello", 1, 3), "ell");
        A("Substring 到尾", TextProcessOps.Substring("hello", 1, null), "ello");
        A("Substring 越界", TextProcessOps.Substring("hello", 10, null), "");
        A("Replace", TextProcessOps.Replace("a-b-c", "-", "+"), "a+b+c");
        A("Replace 空 old 原样", TextProcessOps.Replace("abc", "", "x"), "abc");
        A("Remove", TextProcessOps.Remove("hello", 1, 2), "hlo");
        A("Insert", TextProcessOps.Insert("ac", 1, "b"), "abc");
        A("Append", TextProcessOps.Append("a", "b"), "ab");
        A("Prepend", TextProcessOps.Prepend("a", "b"), "ba");
        A("UrlEncode", TextProcessOps.UrlEncode("a b&c"), "a%20b%26c");
        A("UrlDecode", TextProcessOps.UrlDecode("a%20b%26c"), "a b&c");
        A("HtmlEncode", TextProcessOps.HtmlEncode("<a>&'\""), "&lt;a&gt;&amp;&#39;&quot;");
        A("HtmlDecode", TextProcessOps.HtmlDecode("&lt;a&gt;&amp;&#39;&quot;"), "<a>&'\"");
        A("Base64Encode", TextProcessOps.Base64Encode("hello"), "aGVsbG8=");
        A("Base64Decode", TextProcessOps.Base64Decode("aGVsbG8="), "hello");
        A("EscapeJson", TextProcessOps.EscapeJson("a\"b"), "\"a\\\"b\"");
        A("UnescapeUnicode", TextProcessOps.UnescapeUnicode("a\\u4e2d"), "a中");

   // 编码往返：utf-8 -> gb2312 -> utf-8 应还原
        string enc = TextProcessOps.ConvertEncoding("你好", "utf-8", "gb2312");
        A("ConvertEncoding 往返", TextProcessOps.ConvertEncoding(enc, "gb2312", "utf-8"), "你好");

        A("RemoveBlankLines", TextProcessOps.RemoveBlankLines("a\n\n\nb\n  \nc"), "a\nb\nc");
        A("MergeBlankLines", TextProcessOps.MergeBlankLines("a\n\n\nb"), "a\n\nb");
        A("SortLines asc", TextProcessOps.SortLines("banana\napple\ncherry", false), "apple\nbanana\ncherry");
        A("ReverseLines", TextProcessOps.ReverseLines("a\nb\nc"), "c\nb\na");
        A("ToTitleCase", TextProcessOps.ToTitleCase("hello world"), "Hello World");

        string fmt = TextProcessOps.FormatJson("{\"a\":1}");
        EngineSmokeTests.Assert("FormatJson 缩进", fmt.Contains("\"a\": 1") && fmt.Contains("\n"));

   // 中文不应被转义成 \uXXXX（修复：默认 JavaScriptEncoder 会把非 ASCII 转义）
        string fmtCn = TextProcessOps.FormatJson("{\"name\":\"张三\",\"city\":\"北京\"}");
        EngineSmokeTests.Assert("FormatJson 中文不转义",
            fmtCn.Contains("\"name\": \"张三\"") && fmtCn.Contains("\"city\": \"北京\"") && !fmtCn.Contains("\\u"));

        A("Md5", TextProcessOps.Md5("abc"), "900150983cd24fb0d6963f7d28e17f72");
        A("Sha1", TextProcessOps.Sha1("abc"), "a9993e364706816aba3e25717850c26c9cd0d89d");
        A("Sha256", TextProcessOps.Sha256("abc"), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        A("PadLeft", TextProcessOps.PadLeft("ab", 5, '*'), "***ab");
        A("PadRight", TextProcessOps.PadRight("ab", 5, '*'), "ab***");
        A("ExpandEnvVars", TextProcessOps.ExpandEnvVars("%SystemRoot%"),
            Environment.GetEnvironmentVariable("SystemRoot"));

        A("NumberToChineseCapital", TextProcessOps.NumberToChineseCapital(1234.56m), "壹仟贰佰叁拾肆元伍角陆分");
        A("NumberToChineseCapital 0", TextProcessOps.NumberToChineseCapital(0m), "零元整");
        A("NumberToChineseSimple", TextProcessOps.NumberToChineseSimple(123m), "一百二十三");
        A("ChineseToNumber", TextProcessOps.ChineseToNumber("一百二十三") ?? 0m, 123m);
        A("ChineseToNumber 大写归一", TextProcessOps.ChineseToNumber("壹仟贰佰叁拾肆") ?? 0m, 1234m);
        A("ChineseToNumber 小数", TextProcessOps.ChineseToNumber("三点一四") ?? 0m, 3.14m);
        A("ChineseToNumber 零", TextProcessOps.ChineseToNumber("零") ?? 0m, 0m);
        EngineSmokeTests.Assert("ChineseToNumber 非法返回 null", TextProcessOps.ChineseToNumber("abc") is null);
    }

   // ---------------- 1b) KeyNameResolver 纯逻辑直接断言（按键操作） ----------------
    private static void KeyNameResolverTests()
    {
        Console.WriteLine("  KeyNameResolver 直接断言:");
        static void A(string name, ushort? actual, ushort? expected) => EngineSmokeTests.AssertEq(name, actual, expected);

   // 单字母
        A("a", KeyNameResolver.Resolve("a"), 0x41);
        A("Z", KeyNameResolver.Resolve("Z"), 0x5A);
   // 单数字
        A("0", KeyNameResolver.Resolve("0"), 0x30);
        A("9", KeyNameResolver.Resolve("9"), 0x39);
   // 功能键
        A("F1", KeyNameResolver.Resolve("F1"), 0x70);
        A("F12", KeyNameResolver.Resolve("F12"), 0x7B);
        A("F24", KeyNameResolver.Resolve("F24"), 0x87);
   // 命名键
        A("Enter", KeyNameResolver.Resolve("Enter"), 0x0D);
        A("return", KeyNameResolver.Resolve("return"), 0x0D);
        A("Space", KeyNameResolver.Resolve("Space"), 0x20);
        A("Tab", KeyNameResolver.Resolve("Tab"), 0x09);
        A("CapsLock", KeyNameResolver.Resolve("CapsLock"), 0x14);
        A("NumLock", KeyNameResolver.Resolve("NumLock"), 0x90);
        A("ScrollLock", KeyNameResolver.Resolve("ScrollLock"), 0x91);
        A("Escape", KeyNameResolver.Resolve("Escape"), 0x1B);
        A("esc", KeyNameResolver.Resolve("esc"), 0x1B);
        A("q", KeyNameResolver.Resolve("q"), 0x51);
        A("Left", KeyNameResolver.Resolve("Left"), 0x25);
        A("Up", KeyNameResolver.Resolve("Up"), 0x26);
        A("Down", KeyNameResolver.Resolve("Down"), 0x28);
   // 修饰键
        A("Ctrl", KeyNameResolver.Resolve("Ctrl"), 0x11);
        A("Shift", KeyNameResolver.Resolve("Shift"), 0x10);
        A("Alt", KeyNameResolver.Resolve("Alt"), 0x12);
        A("Win", KeyNameResolver.Resolve("Win"), 0x5B);
   // 数字字面量（十进制 / 十六进制）
        A("十进制65", KeyNameResolver.Resolve("65"), 0x41);
        A("十六进制0x41", KeyNameResolver.Resolve("0x41"), 0x41);
   // VK_XXX 形式
        A("VK_A", KeyNameResolver.Resolve("VK_A"), 0x41);
        A("VK_RETURN", KeyNameResolver.Resolve("VK_RETURN"), 0x0D);
        A("vk_control", KeyNameResolver.Resolve("vk_control"), 0x11);
   // 标点
        A("逗号", KeyNameResolver.Resolve(","), 0xBC);
        A("句号", KeyNameResolver.Resolve("."), 0xBE);
        A("分号", KeyNameResolver.Resolve(";"), 0xBA);
   // 无法识别
        EngineSmokeTests.Assert("KeyNameResolver 无法识别返回 null", KeyNameResolver.Resolve("$$$notakey") is null);
        EngineSmokeTests.Assert("KeyNameResolver 空串返回 null", KeyNameResolver.Resolve("") is null);
   // TryResolve
        EngineSmokeTests.Assert("TryResolve 成功", KeyNameResolver.TryResolve("Enter", out ushort _v) && _v == 0x0D);
        EngineSmokeTests.Assert("TryResolve 失败", !KeyNameResolver.TryResolve("???", out _));
    }

   // ---------------- 2) 模块契约经 ComboEngine 管线验证 ----------------
    private static void PipelineTests()
    {
        Console.WriteLine("  模块契约管线:");

        var reg = new ModuleRegistry();
        var txt = new FakeTextProcess();
        var mouse = new FakeMouseInput();
        var path = new FakeGetSystemPath();
        var proc = new FakeGetActiveProcessInfo();
        var img = new FakeImageBase64();
        var clip = new FakeGetClipboardImage();
        var wait = new FakeWaitClipboardChange();
        var key = new FakeKeyOperation();
        var prog = new FakeReportProgress();
        var clicker = new FakeAutoClicker();
        reg.RegisterModule(txt);
        reg.RegisterModule(mouse);
        reg.RegisterModule(path);
        reg.RegisterModule(proc);
        reg.RegisterModule(img);
        reg.RegisterModule(clip);
        reg.RegisterModule(wait);
        reg.RegisterModule(key);
        reg.RegisterModule(prog);
        reg.RegisterModule(clicker);

   // TextProcess：$$= 插值 + 输出映射（真实 TextProcessOps 经引擎）
        var vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("Assign", P(("target", "n"), ("value", "world"))),
                Step("TextProcess", P(("operation", "toupper"), ("text", "$$=Hello {n}")), O(("result", "res"), ("ok", "ok")))
            }
        });
        EngineSmokeTests.AssertEq("TextProcess $$= 插值+输出映射", vars["res"], "HELLO WORLD");
        EngineSmokeTests.AssertEq("TextProcess ok", vars["ok"], true);

   // TextProcess：@ 变量 + reverse
        vars = RunCombo(reg,
            new ComboAction
            {
                Variables = new List<Variable>(),
                Steps = new List<Step> { Step("TextProcess", P(("operation", "reverse"), ("text", "@t")), O(("result", "r2"))) }
            },
            Vars(("t", "abc")));
        EngineSmokeTests.AssertEq("TextProcess @变量+reverse", vars["r2"], "cba");

   // MouseInput：operation/dx/dy/modifiers 解析（$...= 表达式 / 字面量）+ 输出映射
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("MouseInput",
                    P(("operation", "moveBy"), ("dx", "$=10"), ("dy", "$=5"), ("modifiers", "ctrl")),
                    O(("x", "mx"), ("y", "my"), ("ok", "mok")))
            }
        });
        EngineSmokeTests.AssertEq("MouseInput dx 表达式解析", mouse.Dx, 10);
        EngineSmokeTests.AssertEq("MouseInput dy 表达式解析", mouse.Dy, 5);
        EngineSmokeTests.AssertEq("MouseInput modifiers 解析", mouse.Modifiers, "ctrl");
        EngineSmokeTests.AssertEq("MouseInput x 输出映射", vars["mx"], 100);
        EngineSmokeTests.AssertEq("MouseInput y 输出映射", vars["my"], 200);
        EngineSmokeTests.AssertEq("MouseInput ok 输出映射", vars["mok"], true);

   // GetSystemPath：@ 变量解析 + 已知/未知 folder 分支
        vars = RunCombo(reg,
            new ComboAction
            {
                Variables = new List<Variable>(),
                Steps = new List<Step> { Step("GetSystemPath", P(("folder", "@folderVar")), O(("path", "p"), ("ok", "ok"))) }
            },
            Vars(("folderVar", "Downloads")));
        EngineSmokeTests.AssertEq("GetSystemPath folder 变量解析", path.Folder, "Downloads");
        EngineSmokeTests.AssertEq("GetSystemPath ok=true", vars["ok"], true);
        EngineSmokeTests.Assert("GetSystemPath path 非空", vars["p"] is string ps && ps.Length > 0);

        vars = RunCombo(reg,
            new ComboAction
            {
                Variables = new List<Variable>(),
                Steps = new List<Step> { Step("GetSystemPath", P(("folder", "@folderVar")), O(("ok", "ok"))) }
            },
            Vars(("folderVar", "BadFolder")));
        EngineSmokeTests.AssertEq("GetSystemPath 未知 folder ok=false", vars["ok"], false);

   // GetActiveProcessInfo：无参 + 全输出键回写
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("GetActiveProcessInfo", P(), O(("processName", "pn"), ("pid", "pid"), ("success", "s"), ("ok", "ok")))
            }
        });
        EngineSmokeTests.AssertEq("GetActiveProcessInfo processName", vars["pn"], "app");
        EngineSmokeTests.AssertEq("GetActiveProcessInfo pid", vars["pid"], 1234);
        EngineSmokeTests.AssertEq("GetActiveProcessInfo ok", vars["ok"], true);

   // ImageBase64：encode 回显 + decode 缺 base64 报错
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("ImageBase64", P(("mode", "encode"), ("base64", "QUJD")), O(("base64", "b64"), ("ok", "ok")))
            }
        });
        EngineSmokeTests.AssertEq("ImageBase64 encode base64 回显", vars["b64"], "QUJD");
        EngineSmokeTests.AssertEq("ImageBase64 encode ok", vars["ok"], true);

        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step> { Step("ImageBase64", P(("mode", "decode")), O(("ok", "ok"))) }
        });
        EngineSmokeTests.AssertEq("ImageBase64 decode 缺 base64 ok=false", vars["ok"], false);

   // GetClipboardImage：savePath 解析 + 全输出键回写
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("GetClipboardImage",
                    P(("savePath", "C:\\out.png")),
                    O(("imagePath", "ip"), ("base64", "b64"), ("width", "w"), ("height", "h"), ("ok", "ok")))
            }
        });
        EngineSmokeTests.AssertEq("GetClipboardImage savePath 解析", clip.SavePath, "C:\\out.png");
        EngineSmokeTests.AssertEq("GetClipboardImage imagePath 映射", vars["ip"], "C:\\fake\\clip.png");
        EngineSmokeTests.AssertEq("GetClipboardImage base64 映射", vars["b64"], "QUJD");
        EngineSmokeTests.AssertEq("GetClipboardImage width 映射", vars["w"], 10);
        EngineSmokeTests.AssertEq("GetClipboardImage height 映射", vars["h"], 20);
        EngineSmokeTests.AssertEq("GetClipboardImage ok 映射", vars["ok"], true);

   // WaitClipboardChange：changed 场景输出映射
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("WaitClipboardChange",
                    P(("format", "text")),
                    O(("changed", "changed"), ("format", "fmt"), ("text", "txt"), ("ok", "ok")))
            }
        });
        EngineSmokeTests.AssertEq("WaitClipboardChange changed 映射", vars["changed"], true);
        EngineSmokeTests.AssertEq("WaitClipboardChange format 映射", vars["fmt"], "Text");
        EngineSmokeTests.AssertEq("WaitClipboardChange text 映射", vars["txt"], "hello");
        EngineSmokeTests.AssertEq("WaitClipboardChange ok 映射", vars["ok"], true);

   // WaitClipboardChange：超时 + stopOnTimeout 触发 FlowSignal.Stop，中止后续步骤
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("WaitClipboardChange", P(("simulateTimeout", "true"), ("stopOnTimeout", "true")), O(("timedOut", "to"), ("ok", "ok"))),
                Step("Assign", P(("target", "afterStop"), ("value", "yes")))
            }
        });
        EngineSmokeTests.AssertEq("WaitClipboardChange 超时 timedOut", vars["to"], true);
        EngineSmokeTests.AssertEq("WaitClipboardChange 超时 ok", vars["ok"], true);
        EngineSmokeTests.Assert("WaitClipboardChange 超时中止使后续步骤未执行", !vars.ContainsKey("afterStop"));

   // KeyOperation：键值解析 + 全输出键回写（getState 场景，离线模拟按下）
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("KeyOperation",
                    P(("operation", "getState"), ("key", "Enter"), ("modifiers", "ctrl+shift")),
                    O(("isDown", "down"), ("isLocked", "locked"), ("ok", "ok")))
            }
        });
        EngineSmokeTests.AssertEq("KeyOperation 键值解析 Enter->0x0D", key.ResolvedVk, 0x0D);
        EngineSmokeTests.AssertEq("KeyOperation modifiers 解析", key.Modifiers, "ctrl+shift");
        EngineSmokeTests.AssertEq("KeyOperation isDown 映射", vars["down"], true);
        EngineSmokeTests.AssertEq("KeyOperation isLocked 映射", vars["locked"], false);
        EngineSmokeTests.AssertEq("KeyOperation ok 映射", vars["ok"], true);

   // KeyOperation：无法识别的按键名 -> ok=false
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step> { Step("KeyOperation", P(("operation", "down"), ("key", "notAKey")), O(("ok", "ok"))) }
        });
        EngineSmokeTests.AssertEq("KeyOperation 未知按键 ok=false", vars["ok"], false);

   // ReportProgress：show 参数解析 + 全输出键回写
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("ReportProgress",
                    P(("operation", "show"), ("value", "$=40"), ("title", "处理中"), ("text", "正在复制")),
                    O(("ok", "ok")))
            }
        });
        EngineSmokeTests.AssertEq("ReportProgress operation 解析", prog.Operation, "show");
        EngineSmokeTests.AssertEq("ReportProgress value 表达式解析", prog.Value, 40);
        EngineSmokeTests.AssertEq("ReportProgress title 解析", prog.Title, "处理中");
        EngineSmokeTests.AssertEq("ReportProgress text 解析", prog.Text, "正在复制");
        EngineSmokeTests.AssertEq("ReportProgress ok 映射", vars["ok"], true);

   // ReportProgress：value 越界自动夹取
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step> { Step("ReportProgress", P(("operation", "update"), ("value", "250")), O(("ok", "ok"))) }
        });
        EngineSmokeTests.AssertEq("ReportProgress value 夹取 100", prog.Value, 100);

   // ReportProgress：close 操作
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step> { Step("ReportProgress", P(("operation", "close")), O(("ok", "ok"))) }
        });
        EngineSmokeTests.AssertEq("ReportProgress close operation", prog.Operation, "close");
        EngineSmokeTests.AssertEq("ReportProgress close ok", vars["ok"], true);

   // AutoClicker：count/interval/button/confirmSeconds 解析 + 全输出键回写
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step>
            {
                Step("AutoClicker",
                    P(("count", "$=10"), ("interval", "0.5"), ("button", "right"), ("confirmSeconds", "2")),
                    O(("clicked", "clicked"), ("cancelled", "cancelled")))
            }
        });
        EngineSmokeTests.AssertEq("AutoClicker count 表达式解析", clicker.Count, 10);
        EngineSmokeTests.AssertEq("AutoClicker interval 解析", clicker.IntervalMs, 500);
        EngineSmokeTests.AssertEq("AutoClicker button 解析", clicker.Button, "right");
        EngineSmokeTests.AssertEq("AutoClicker confirmSeconds 解析", clicker.ConfirmSeconds, 2);
        EngineSmokeTests.AssertEq("AutoClicker clicked 映射", vars["clicked"], 10);
        EngineSmokeTests.AssertEq("AutoClicker cancelled 映射", vars["cancelled"], false);

   // AutoClicker：默认值回退（count=50/interval=2/left/confirmSeconds=3）
        vars = RunCombo(reg, new ComboAction
        {
            Variables = new List<Variable>(),
            Steps = new List<Step> { Step("AutoClicker", P(), O(("clicked", "clicked"), ("cancelled", "cancelled"))) }
        });
        EngineSmokeTests.AssertEq("AutoClicker 默认 count", clicker.Count, 50);
        EngineSmokeTests.AssertEq("AutoClicker 默认 interval 2000ms", clicker.IntervalMs, 2000);
        EngineSmokeTests.AssertEq("AutoClicker 默认 button left", clicker.Button, "left");
        EngineSmokeTests.AssertEq("AutoClicker 默认 confirmSeconds", clicker.ConfirmSeconds, 3);
        EngineSmokeTests.AssertEq("AutoClicker 默认 clicked 映射", vars["clicked"], 50);
    }

   // ---------------- 运行辅助 ----------------
    private static Dictionary<string, object?> RunCombo(IModuleRegistry reg, ComboAction combo,
        Dictionary<string, object?>? initialVars = null)
    {
        var ctx = new StepContext
        {
            Variables = initialVars ?? new Dictionary<string, object?>(),
            Cancellation = CancellationToken.None
        };
        new ComboEngine(reg).ExecuteAsync(combo, ctx, CancellationToken.None).GetAwaiter().GetResult();
        return ctx.Variables;
    }

    private static Dictionary<string, object?> Vars(params (string, object?)[] kv)
    {
        var d = new Dictionary<string, object?>();
        foreach (var (k, v) in kv) d[k] = v;
        return d;
    }

    private static Dictionary<string, string> P(params (string, string)[] kv)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, v) in kv) d[k] = v;
        return d;
    }

    private static Dictionary<string, string> O(params (string, string)[] kv)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, v) in kv) d[k] = v;
        return d;
    }

    private static Step Step(string module, Dictionary<string, string>? @params = null,
        Dictionary<string, string>? outputs = null)
    {
        return new Step
        {
            Module = module,
            Params = @params ?? new Dictionary<string, string>(),
            Outputs = outputs ?? new Dictionary<string, string>(),
            Children = new List<Step>()
        };
    }

   // ---------------- 解析小工具（镜像 FeatureModuleHelpers，供假模块使用） ----------------
    private static int ParseInt(string s, int fallback = 0) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    private static int? ParseNullableInt(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : (int?)null;
    }

    private static decimal ParseDecimal(string s, decimal fallback = 0) =>
        decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal v) ? v : fallback;

    private static char ParseChar(string s) => string.IsNullOrEmpty(s) ? ' ' : s[0];

   // ---------------- 离线假模块（镜像 App 层 5 模块的参数/输出契约） ----------------
    internal sealed class FakeTextProcess : IActionModule
    {
        public string Type => "TextProcess";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            var r = new ModuleResult();
            string op = (ctx.GetParam("operation", "toupper") ?? "toupper").Trim().ToLowerInvariant();
            string text = ctx.GetParam("text");
            string result = op switch
            {
                "toupper" => TextProcessOps.ToUpper(text),
                "tolower" => TextProcessOps.ToLower(text),
                "reverse" => TextProcessOps.Reverse(text),
                "trim" => TextProcessOps.Trim(text, ctx.GetParam("mode")),
                "substring" => TextProcessOps.Substring(text, ParseInt(ctx.GetParam("start")), ParseNullableInt(ctx.GetParam("length"))),
                "replace" => TextProcessOps.Replace(text, ctx.GetParam("old"), ctx.GetParam("newValue")),
                "remove" => TextProcessOps.Remove(text, ParseInt(ctx.GetParam("start")), ParseNullableInt(ctx.GetParam("length"))),
                "insert" => TextProcessOps.Insert(text, ParseInt(ctx.GetParam("index")), ctx.GetParam("text2")),
                "append" => TextProcessOps.Append(text, ctx.GetParam("text2")),
                "prepend" => TextProcessOps.Prepend(text, ctx.GetParam("text2")),
                "urlencode" => TextProcessOps.UrlEncode(text),
                "urldecode" => TextProcessOps.UrlDecode(text),
                "htmlencode" => TextProcessOps.HtmlEncode(text),
                "htmldecode" => TextProcessOps.HtmlDecode(text),
                "base64encode" => TextProcessOps.Base64Encode(text),
                "base64decode" => TextProcessOps.Base64Decode(text),
                "removeblanklines" => TextProcessOps.RemoveBlankLines(text),
                "mergeblanklines" => TextProcessOps.MergeBlankLines(text),
                "sortlinesasc" => TextProcessOps.SortLines(text, false),
                "sortlinesdesc" => TextProcessOps.SortLines(text, true),
                "reverselines" => TextProcessOps.ReverseLines(text),
                "md5" => TextProcessOps.Md5(text),
                "sha1" => TextProcessOps.Sha1(text),
                "sha256" => TextProcessOps.Sha256(text),
                "padleft" => TextProcessOps.PadLeft(text, ParseInt(ctx.GetParam("width")), ParseChar(ctx.GetParam("padChar"))),
                "padright" => TextProcessOps.PadRight(text, ParseInt(ctx.GetParam("width")), ParseChar(ctx.GetParam("padChar"))),
                "expandenvvars" => TextProcessOps.ExpandEnvVars(text),
                "numbertochinesecapital" => TextProcessOps.NumberToChineseCapital(ParseDecimal(text)),
                "numbertochinesesimple" => TextProcessOps.NumberToChineseSimple(ParseDecimal(text)),
                "chinesetonumber" => TextProcessOps.ChineseToNumber(text) is { } v
                    ? v.ToString(CultureInfo.InvariantCulture) : string.Empty,
                _ => text
            };
            r.Outputs["result"] = result;
            r.Outputs["ok"] = true;
            return Task.FromResult(r);
        }
    }

    internal sealed class FakeMouseInput : IActionModule
    {
        public string Type => "MouseInput";
        public string Op = "";
        public int Dx, Dy, X, Y, Times;
        public string Button = "", Modifiers = "";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            Op = (ctx.GetParam("operation", "getPosition") ?? "getPosition").Trim().ToLowerInvariant();
            Dx = ParseInt(ctx.GetParam("dx"));
            Dy = ParseInt(ctx.GetParam("dy"));
            X = ParseInt(ctx.GetParam("x"));
            Y = ParseInt(ctx.GetParam("y"));
            Button = (ctx.GetParam("button", "left") ?? "left").Trim().ToLowerInvariant();
            Times = ParseInt(ctx.GetParam("times"), 1);
            Modifiers = ctx.GetParam("modifiers", "none") ?? "none";

            var r = new ModuleResult();
            r.Outputs["x"] = 100;
            r.Outputs["y"] = 200;
            r.Outputs["ok"] = true;
            return Task.FromResult(r);
        }
    }

    internal sealed class FakeGetSystemPath : IActionModule
    {
        public string Type => "GetSystemPath";
        public string Folder = "";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            Folder = (ctx.GetParam("folder", "Desktop") ?? "Desktop").Trim();
            var r = new ModuleResult();
            if (Folder.Equals("BadFolder", StringComparison.OrdinalIgnoreCase))
            {
                r.Outputs["ok"] = false;
                r.Outputs["error"] = "未知 folder：" + Folder;
            }
            else
            {
                r.Outputs["path"] = "C:\\fake\\" + Folder;
                r.Outputs["ok"] = true;
            }

            return Task.FromResult(r);
        }
    }

    internal sealed class FakeGetActiveProcessInfo : IActionModule
    {
        public string Type => "GetActiveProcessInfo";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            var r = new ModuleResult();
            r.Outputs["path"] = "C:\\app.exe";
            r.Outputs["processName"] = "app";
            r.Outputs["pid"] = 1234;
            r.Outputs["success"] = true;
            r.Outputs["ok"] = true;
            return Task.FromResult(r);
        }
    }

    internal sealed class FakeImageBase64 : IActionModule
    {
        public string Type => "ImageBase64";
        public string Mode = "";
        public string B64 = "";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            Mode = (ctx.GetParam("mode", "encode") ?? "encode").Trim().ToLowerInvariant();
            B64 = ctx.GetParam("base64");
            var r = new ModuleResult();
            if (string.IsNullOrWhiteSpace(B64))
            {
                r.Outputs["ok"] = false;
                r.Outputs["error"] = "未提供 base64";
            }
            else
            {
                r.Outputs["base64"] = B64;
                r.Outputs["width"] = 1;
                r.Outputs["height"] = 1;
                r.Outputs["imagePath"] = "C:\\fake\\out.png";
                r.Outputs["ok"] = true;
            }

            return Task.FromResult(r);
        }
    }

    internal sealed class FakeGetClipboardImage : IActionModule
    {
        public string Type => "GetClipboardImage";
        public string SavePath = "";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            SavePath = ctx.GetParam("savePath") ?? "";
            var r = new ModuleResult();
            r.Outputs["imagePath"] = "C:\\fake\\clip.png";
            r.Outputs["base64"] = "QUJD";
            r.Outputs["width"] = 10;
            r.Outputs["height"] = 20;
            r.Outputs["ok"] = true;
            return Task.FromResult(r);
        }
    }

    internal sealed class FakeWaitClipboardChange : IActionModule
    {
        public string Type => "WaitClipboardChange";
        public int Timeout;
        public string Format = "";
        public bool StopOnTimeout;
        public bool SimTimeout;

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            Timeout = ParseInt(ctx.GetParam("timeout"), 5000);
            Format = (ctx.GetParam("format", "any") ?? "any").Trim().ToLowerInvariant();
            StopOnTimeout = !string.Equals(ctx.GetParam("stopOnTimeout", "true"), "false", StringComparison.OrdinalIgnoreCase);
            SimTimeout = string.Equals(ctx.GetParam("simulateTimeout"), "true", StringComparison.OrdinalIgnoreCase);

            var r = new ModuleResult();
            if (SimTimeout)
            {
                r.Outputs["changed"] = false;
                r.Outputs["timedOut"] = true;
                r.Outputs["format"] = string.Empty;
                r.Outputs["ok"] = true;
                if (StopOnTimeout) r.Signal = FlowSignal.Stop;
            }
            else
            {
                r.Outputs["changed"] = true;
                r.Outputs["timedOut"] = false;
                r.Outputs["format"] = "Text";
                r.Outputs["text"] = "hello";
                r.Outputs["ok"] = true;
            }

            return Task.FromResult(r);
        }
    }

    internal sealed class FakeKeyOperation : IActionModule
    {
        public string Type => "KeyOperation";
        public string Operation = "";
        public string KeyName = "";
        public ushort ResolvedVk;
        public string Modifiers = "";
        public bool Resolved;

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            Operation = (ctx.GetParam("operation", "getState") ?? "getState").Trim().ToLowerInvariant();
            KeyName = ctx.GetParam("key") ?? "";
            Modifiers = ctx.GetParam("modifiers", "none") ?? "none";
   // 直接复用真实 KeyNameResolver（Core 公共类型，离线可用），验证按键名解析契约
            Resolved = KeyNameResolver.TryResolve(KeyName, out ResolvedVk);

            var r = new ModuleResult();
            if (!Resolved)
            {
                r.Outputs["ok"] = false;
                r.Outputs["error"] = "无法识别按键名：" + KeyName;
                return Task.FromResult(r);
            }

            switch (Operation)
            {
                case "getstate":
                    r.Outputs["isDown"] = true;   // 离线模拟：视为按下
                    r.Outputs["isLocked"] = false; // 离线模拟：未锁定
                    break;
                case "down":
                case "up":
                    break;
                default:
                    r.Outputs["ok"] = false;
                    return Task.FromResult(r);
            }

            r.Outputs["ok"] = true;
            return Task.FromResult(r);
        }
    }

    internal sealed class FakeReportProgress : IActionModule
    {
        public string Type => "ReportProgress";
        public string Operation = "";
        public int Value;
        public string Title = "";
        public string Text = "";

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            Operation = (ctx.GetParam("operation", "show") ?? "show").Trim().ToLowerInvariant();
            int v = ParseInt(ctx.GetParam("value"), 0);
            v = Math.Max(0, Math.Min(100, v));
            Value = v;
            Title = ctx.GetParam("title", "进度");
            string t = ctx.GetParam("text");
            if (string.IsNullOrEmpty(t)) t = ctx.GetParam("message");
            Text = t ?? "";

            var r = new ModuleResult();
            r.Outputs["ok"] = true;
            return Task.FromResult(r);
        }
    }

   /// <summary>镜像 AutoClicker 的参数/输出契约（离线不调用 Win32；守护 count/interval/button/confirmSeconds 解析与 clicked/cancelled 输出键）。</summary>
    internal sealed class FakeAutoClicker : IActionModule
    {
        public string Type => "AutoClicker";
        public int Count;
        public int IntervalMs;
        public string Button = "";
        public int ConfirmSeconds;

        public Task<ModuleResult> ExecuteAsync(StepContext ctx, CancellationToken ct)
        {
            Count = Math.Max(0, ParseInt(ctx.GetParam("count"), 50));
            double intervalSec = Math.Max(0.05, ParseDouble(ctx.GetParam("interval"), 2));
            IntervalMs = (int)Math.Round(intervalSec * 1000);
            ConfirmSeconds = Math.Max(0, ParseInt(ctx.GetParam("confirmSeconds"), 3));
            Button = (ctx.GetParam("button").Trim().ToLowerInvariant() is { Length: > 0 } b ? b : "left");

            var r = new ModuleResult();
            r.Outputs["clicked"] = Count;   // 离线模拟：视为全部完成（真实模块按实际次数回写）
            r.Outputs["cancelled"] = false;
            return Task.FromResult(r);
        }

        private static double ParseDouble(string s, double fallback = 0) =>
            double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double v) ? v : fallback;
    }
}
