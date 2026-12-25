using System;
using System.Drawing;

namespace RotoPad.App.Services;

public enum MouseButton
{
    Left,
    Right,
    Middle,
    X1,
    X2
}

public class MouseHookEventArgs : EventArgs
{
    public MouseButton Button { get; init; }

    public Point Point { get; init; }

   /// <summary>true=按键按下；false=按键抬起。抬起事件用于实现“按住 N 毫秒才触发”等手势。</summary>
    public bool IsDown { get; init; } = true;
}

/// <summary>全局低级鼠标钩子服务。</summary>
public interface IMouseHookService : IDisposable
{
   /// <summary>
   /// 任意鼠标按键按下/抬起时触发。监听器返回 true 表示已处理并吞掉该事件
   /// （其它应用程序将不会收到该次按键，例如拦截中键以禁用滚轮/中键默认行为）。
   /// 注意：对于“抬起”事件返回 true 同样会吞掉该次抬起，配合按下时吞掉可实现“短按透传、长按拦截”。
   /// </summary>
    event Func<MouseHookEventArgs, bool>? MouseEvent;

   /// <summary>最近一次钩子回调被调用的时间戳（Stopwatch ticks），用于检测系统静默卸钩。</summary>
    long LastEventTick { get; }

    void Start();

    void Stop();
}
