using System;

namespace RotoPad.App.Services;

/// <summary>全局键盘热键服务。</summary>
public interface IGlobalHotkeyService
{
   /// <summary>热键被按下时触发，参数携带注册时传入的 Tag（用于区分不同热键）。</summary>
    event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

   /// <summary>注册一个组合键；tag 用于区分来源（面板热键 / 某个动作）。返回内部 id，-1 表示注册失败。</summary>
    int Register(string combo, object? tag = null);

   /// <summary>注销指定 id 的热键。</summary>
    void Unregister(int id);

   /// <summary>注销全部已注册热键。</summary>
    void UnregisterAll();

   /// <summary>探测某个组合键当前是否可被本进程注册（注册后立刻注销，不改变既有状态）。</summary>
    bool TryProbe(string combo);
}
