using System.Collections.Generic;

namespace RotoPad.App.Services;

/// <summary>
/// 事件触发上下文：携带事件输出参数（供条件匹配 / 过滤表达式 / 参数插值使用）+ 原始事件对象。
/// </summary>
public class EventContext
{
   /// <summary>事件输出的键值参数（如 processName / changeType / cliptext）。键不区分大小写。</summary>
    public Dictionary<string, object?> Output { get; } = new(StringComparer.OrdinalIgnoreCase);

   /// <summary>原始事件参数（如 ManagementBaseObject / FileSystemEventArgs），便于高级调试。</summary>
    public object? Source { get; set; }
}
