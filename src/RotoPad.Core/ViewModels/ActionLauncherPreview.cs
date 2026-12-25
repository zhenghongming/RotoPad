using System.Linq;
using System.Text;
using RotoPad.Core.Models;

namespace RotoPad.Core.ViewModels;

/// <summary>
/// 搜索启动器选中动作的“多列预览”信息。
/// 将 ActionBase 归一为一组可直接绑定的只读字符串/数值，避免 XAML 中编写类型分支逻辑。
/// 纯数据 + 纯逻辑，零 WPF 依赖，可在离线测试（RotoPad.Tests）中直接验证。
/// </summary>
public class ActionPreviewInfo
{
   /// <summary>图标源（与 ActionBase.Icon 一致，供 IconSourceConverter 复用）。</summary>
    public string? Icon { get; }

   /// <summary>动作名称。</summary>
    public string Name { get; }

   /// <summary>类型中文标签：简单 / 组合 / 文本。</summary>
    public string TypeLabel { get; }

   /// <summary>所属分组（可空）。</summary>
    public string? Group { get; }

   /// <summary>全局快捷键（可空）。</summary>
    public string? Hotkey { get; }

   /// <summary>操作类型中文（简单动作的具体内置类型，如“启动程序”；文本=“文本指令”；组合=“组合动作”）。</summary>
    public string? Operation { get; }

   /// <summary>主目标：简单=程序/网址/按键文本/脚本；文本=内容模板；组合=空（用步骤摘要代替）。</summary>
    public string? Target { get; }

   /// <summary>目标行的展示标签：文本动作为“内容”，其余为“目标”。</summary>
    public string TargetLabel { get; }

   /// <summary>组合动作步骤数（非组合为 null）。</summary>
    public int? StepCount { get; }

   /// <summary>组合动作步骤摘要（“打开记事本 → 发送文本 → …”，超出 5 步截断）。</summary>
    public string? StepSummary { get; }

   /// <summary>文本动作：完成后是否追加回车。</summary>
    public bool AppendEnter { get; }

   /// <summary>文本动作：是否通过剪贴板粘贴。</summary>
    public bool SendViaClipboard { get; }

   /// <summary>是否存在可展示的详情（用于隐藏空属性区域）。</summary>
    public bool HasDetail { get; }

    public ActionPreviewInfo(
        string? icon, string name, string typeLabel,
        string? group, string? hotkey, string? operation, string? target, string targetLabel,
        int? stepCount, string? stepSummary, bool appendEnter, bool sendViaClipboard, bool hasDetail)
    {
        Icon = icon;
        Name = name;
        TypeLabel = typeLabel;
        Group = group;
        Hotkey = hotkey;
        Operation = operation;
        Target = target;
        TargetLabel = targetLabel;
        StepCount = stepCount;
        StepSummary = stepSummary;
        AppendEnter = appendEnter;
        SendViaClipboard = sendViaClipboard;
        HasDetail = hasDetail;
    }
}

/// <summary>
/// 构建选中动作的预览信息。纯静态、零 WPF 依赖。
/// </summary>
public static class ActionLauncherPreview
{
   /// <summary>简单动作内置类型 → 中文标签（与动作编辑器的类型下拉保持一致）。</summary>
    private static string SimpleTypeLabel(SimpleActionType t) => t switch
    {
        SimpleActionType.LaunchApp => "启动程序",
        SimpleActionType.OpenUrl => "打开网址",
        SimpleActionType.SendKeys => "发送按键",
        SimpleActionType.SendText => "文本列表",
        SimpleActionType.RunScript => "运行脚本",
        SimpleActionType.OpenFolderList => "文件（夹）列表",
        _ => t.ToString(),
    };

   /// <summary>根据动作构造预览信息；action 为 null 时返回 null。</summary>
    public static ActionPreviewInfo? Build(ActionBase? action)
    {
        if (action is null)
        {
            return null;
        }

        string typeLabel = action.Kind switch
        {
            ActionKind.Simple => "简单动作",
            ActionKind.Combo => "组合动作",
            ActionKind.Text => "文本动作",
            _ => action.Kind.ToString(),
        };

        string? operation = null;
        string? target = null;
        int? stepCount = null;
        string? stepSummary = null;
        bool appendEnter = false;
        bool sendViaClipboard = false;

        switch (action)
        {
            case SimpleAction sa:
                var def = sa.Simple;
                operation = SimpleTypeLabel(def.Type);
                target = ExtractSimpleTarget(def);
                break;
            case ComboAction ca:
                stepCount = ca.Steps.Count;
                stepSummary = BuildStepSummary(ca.Steps);
                break;
            case TextAction ta:
                operation = "文本指令";
                target = ta.Text.Content;
                appendEnter = ta.Text.AppendEnter;
                sendViaClipboard = ta.Text.SendViaClipboard;
                break;
        }

        bool hasDetail = !string.IsNullOrEmpty(operation)
                         || !string.IsNullOrEmpty(target)
                         || stepCount is > 0
                         || !string.IsNullOrEmpty(stepSummary);

   // 文本动作的目标是“内容模板”，其余类型是“目标”（程序/网址/按键/脚本）。
        string targetLabel = action.Kind == ActionKind.Text ? "内容" : "目标";

        return new ActionPreviewInfo(
            action.Icon, action.Name, typeLabel,
            action.Group, action.Hotkey, operation, target, targetLabel,
            stepCount, stepSummary, appendEnter, sendViaClipboard, hasDetail);
    }

   /// <summary>从简单动作定义抽取主目标字符串（组合 程序+参数 / 网址 / 按键文本 / 脚本首行）。</summary>
    private static string? ExtractSimpleTarget(SimpleActionDef def)
    {
        switch (def.Type)
        {
            case SimpleActionType.LaunchApp:
                if (string.IsNullOrWhiteSpace(def.Exe))
                {
                    return null;
                }

                var sb = new StringBuilder(def.Exe);
                if (!string.IsNullOrWhiteSpace(def.Args))
                {
                    sb.Append(' ').Append(def.Args);
                }

                return sb.ToString();
            case SimpleActionType.OpenUrl:
                return string.IsNullOrWhiteSpace(def.Url) ? null : def.Url;
            case SimpleActionType.SendKeys:
            case SimpleActionType.SendText:
                return string.IsNullOrWhiteSpace(def.Text) ? null : def.Text;
            case SimpleActionType.RunScript:
                if (string.IsNullOrWhiteSpace(def.Script))
                {
                    return null;
                }

   // 仅取首行非空作为预览，避免大段脚本撑爆面板。
                var firstLine = def.Script
                    .Split('\n')
                    .Select(l => l.Trim())
                    .FirstOrDefault(l => l.Length > 0);
                return firstLine is null ? null : $"[{def.Engine}] {firstLine}";
            default:
                return null;
        }
    }

   /// <summary>组合步骤摘要：取步骤 Module 名（截断 16 字）以“ → ”连接，最多 5 步，超出加“…”。</summary>
    private static string? BuildStepSummary(System.Collections.Generic.IReadOnlyList<Step> steps)
    {
        if (steps.Count == 0)
        {
            return null;
        }

        const int maxSteps = 5;
        const int maxModuleLen = 16;
        var parts = new System.Collections.Generic.List<string>(maxSteps);
        for (int i = 0; i < steps.Count && i < maxSteps; i++)
        {
            var m = steps[i].Module ?? string.Empty;
            if (m.Length > maxModuleLen)
            {
                m = m.Substring(0, maxModuleLen) + "…";
            }

            parts.Add(string.IsNullOrEmpty(m) ? "(未命名)" : m);
        }

        var summary = string.Join(" → ", parts);
        if (steps.Count > maxSteps)
        {
            summary += " → …";
        }

        return summary;
    }
}
