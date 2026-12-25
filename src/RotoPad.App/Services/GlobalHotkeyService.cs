using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services;

/// <summary>
/// 基于 RegisterHotKey 的全局热键（P/Invoke，零依赖）。
/// 通过隐藏的 WPF 窗口句柄接收 WM_HOTKEY 消息。
/// 支持按 id 记录来源 Tag，从而区分“面板热键”与“某个动作的热键”。
/// </summary>
public class GlobalHotkeyService : IGlobalHotkeyService, IDisposable
{
    private readonly IntPtr _hwnd;
    private readonly HwndSource _source;
    private readonly Dictionary<int, uint> _ids = new();
    private readonly Dictionary<int, uint> _modOf = new();
    private int _nextId = 1;

    public event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    public GlobalHotkeyService(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _source = HwndSource.FromHwnd(hwnd)
                  ?? throw new InvalidOperationException("无法获取窗口句柄的消息源。");
        _source.AddHook(WndProc);
    }

    public int Register(string combo, object? tag = null)
    {
        var (mod, vk) = HotkeyParser.Parse(combo);
        if (vk == 0)
        {
            return -1;
        }

        var id = _nextId++;
        if (NativeMethods.RegisterHotKey(_hwnd, id, mod, vk))
        {
            _ids[id] = vk;
            _modOf[id] = mod;
            _tagOf[id] = tag;
            return id;
        }

        _nextId--;
        return -1;
    }

    public void Unregister(int id)
    {
        if (_ids.Remove(id))
        {
            NativeMethods.UnregisterHotKey(_hwnd, id);
            _tagOf.Remove(id);
            _modOf.Remove(id);
        }
    }

    public void UnregisterAll()
    {
        foreach (var id in _ids.Keys.ToList())
        {
            NativeMethods.UnregisterHotKey(_hwnd, id);
        }

        _ids.Clear();
        _tagOf.Clear();
        _modOf.Clear();
    }

    public bool TryProbe(string combo)
    {
        var (mod, vk) = HotkeyParser.Parse(combo);
        if (vk == 0)
        {
            return false;
        }

   // 捕获当前全部注册（id/mod/vk/tag），随后全部释放，
   // 使探测结果只反映“系统 / 其它程序”是否占用该组合，
   // 避免被本程序自身已注册的热键误判为“占用”（例如把某动作热键设成面板的组合）。
        var snapshot = new List<(int id, uint mod, uint vk, object? tag)>();
        foreach (var kv in _ids)
        {
            snapshot.Add((kv.Key,
                _modOf.TryGetValue(kv.Key, out var m) ? m : 0u,
                kv.Value,
                _tagOf.TryGetValue(kv.Key, out var t) ? t : null));
        }

        UnregisterAll();

        bool ok = false;
        try
        {
   // 临时 id（不与 _nextId 序列冲突），能注册说明当前空闲，注册后立刻注销。
            const int probeId = 0x7FFE;
            ok = NativeMethods.RegisterHotKey(_hwnd, probeId, mod, vk);
            if (ok)
            {
                NativeMethods.UnregisterHotKey(_hwnd, probeId);
            }
        }
        finally
        {
   // 还原本服务全部注册（尽力恢复；失败仅记录日志，不影响探测结论）。
            foreach (var s in snapshot)
            {
                if (NativeMethods.RegisterHotKey(_hwnd, s.id, s.mod, s.vk))
                {
                    _ids[s.id] = s.vk;
                    _modOf[s.id] = s.mod;
                    _tagOf[s.id] = s.tag;
                }
                else
                {
                    Logger.Warn($"TryProbe 还原热键注册失败：id={s.id}");
                }
            }
        }

        return ok;
    }

    private readonly Dictionary<int, object?> _tagOf = new();

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            handled = true;
            int id = wParam.ToInt32();
            object? tag = _tagOf.TryGetValue(id, out var t) ? t : null;
            HotkeyPressed?.Invoke(this, new HotkeyPressedEventArgs { Tag = tag });
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
    }
}
