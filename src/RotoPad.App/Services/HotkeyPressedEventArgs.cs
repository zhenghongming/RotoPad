using System;

namespace RotoPad.App.Services;

/// <summary>全局热键被按下时携带的参数；Tag 用于区分“面板热键”与“某个动作的热键”。</summary>
public class HotkeyPressedEventArgs : EventArgs
{
    public object? Tag { get; init; }
}
