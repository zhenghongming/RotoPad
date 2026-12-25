using System;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services.EventSources;

/// <summary>事件源基类：提供统一的安全触发（Fired）封装，子类只需实现 Start/Dispose。</summary>
public abstract class EventSourceBase : IEventSource
{
    public abstract string EventType { get; }

    public event EventHandler<EventContext>? Fired;

   /// <summary>构造并触发事件；异常被吞掉并记录，避免单个源拖垮引擎。</summary>
    protected void Raise(Action<EventContext> build)
    {
        var handler = Fired;
        if (handler is null) return;
        try
        {
            var ctx = new EventContext();
            build(ctx);
            handler(this, ctx);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"事件源 {EventType} 触发异常");
        }
    }

    public abstract void Start();

    public virtual void Dispose()
    {
        Fired = null;
    }
}
