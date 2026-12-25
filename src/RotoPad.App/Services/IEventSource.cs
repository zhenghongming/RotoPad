namespace RotoPad.App.Services;

/// <summary>
/// 事件源统一抽象（设计文档 §11.4）。每个可本地实现的系统事件实现一个 IEventSource，
/// 引擎按 EventType 取得对应源并订阅其 Fired 事件。
/// </summary>
public interface IEventSource : System.IDisposable
{
   /// <summary>事件类型标识（如 "ProcessStarted"），须与 EventTriggerRule.EventType 一致。</summary>
    string EventType { get; }

   /// <summary>开始订阅 OS 事件（在引擎订阅 Fired 之后调用）。</summary>
    void Start();

   /// <summary>事件触发时发出，携带 <see cref="EventContext"/>。</summary>
    event System.EventHandler<EventContext> Fired;
}
