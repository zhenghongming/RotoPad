namespace RotoPad.Core.Models;

/// <summary>
/// 事件触发规则（设计文档 §3.7 / §11.2）。
/// 持久化于 config.json 的 AppConfig.EventTriggers。
/// </summary>
public class EventTriggerRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

   /// <summary>事件类型（见 EventSourceCatalog 的 EventType 常量，如 ProcessStarted / FileSystem）。</summary>
    public string EventType { get; set; } = string.Empty;

   /// <summary>说明（便于辨识）。</summary>
    public string Description { get; set; } = string.Empty;

   /// <summary>
   /// 条件：键=条件名（如 processName / changeType），值=匹配值。
   /// 值支持：单值 / "a;b" 多值任一匹配 / "regex:..." 正则匹配；比较忽略大小写。
   /// </summary>
    public Dictionary<string, string> Conditions { get; set; } = new();

   /// <summary>可选过滤表达式（返回 bool），用 DynamicExpresso 风格求值（项目内置 ExpressionEngine），变量=事件输出参数。</summary>
    public string? FilterExpression { get; set; }

   /// <summary>目标动作：动作 Id 或 不重复的动作名称。</summary>
    public string? ActionRef { get; set; }

   /// <summary>传给动作的参数（支持 {输出参数} 插值），预留。</summary>
    public string? Params { get; set; }

   /// <summary>匹配后延时秒数再执行。</summary>
    public int DelaySeconds { get; set; }

   /// <summary>限定主机名；为空表示不限。</summary>
    public string? LimitHost { get; set; }

   /// <summary>是否启用。</summary>
    public bool Enabled { get; set; } = true;

   /// <summary>命中后是否停止后续同事件规则（同一次事件内）。</summary>
    public bool StopAfterMatch { get; set; }

   /// <summary>浅拷贝（Conditions 字典单独复制）。</summary>
    public EventTriggerRule Clone() => new()
    {
        Id = Id,
        EventType = EventType,
        Description = Description,
        Conditions = new Dictionary<string, string>(Conditions),
        FilterExpression = FilterExpression,
        ActionRef = ActionRef,
        Params = Params,
        DelaySeconds = DelaySeconds,
        LimitHost = LimitHost,
        Enabled = Enabled,
        StopAfterMatch = StopAfterMatch,
    };
}
