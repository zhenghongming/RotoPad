using System;
using System.Runtime.InteropServices;
using System.Threading;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services.EventSources;

/// <summary>
/// 设备闲置 / 连续使用事件源：轮询 GetLastInputInfo 判断空闲时长。
/// targetIdle=true → 进入闲置（超过阈值）时触发一次（EventType=Idle）；
/// targetIdle=false → 由闲置恢复使用（EventType=Active）时触发一次。
/// 输出：seconds（触发时的闲置秒数）。
/// </summary>
public sealed class IdleActiveSource : EventSourceBase
{
    public override string EventType => _targetIdle ? EventSourceCatalog.Idle : EventSourceCatalog.Active;

    private readonly bool _targetIdle;
    private readonly int _thresholdSeconds = 300; // 默认 5 分钟判定为闲置
    private System.Threading.Timer? _timer;
    private bool _isIdle;

    public IdleActiveSource(bool targetIdle)
    {
        _targetIdle = targetIdle;
    }

    public override void Start()
    {
        _isIdle = false;
        _timer = new System.Threading.Timer(_ => Poll(), null, 2000, 2000);
    }

    private void Poll()
    {
        int idleSec = GetIdleSeconds();
        bool nowIdle = idleSec >= _thresholdSeconds;

        if (nowIdle && !_isIdle)
        {
   // 刚进入闲置
            if (_targetIdle)
            {
                Raise(ctx => ctx.Output["seconds"] = idleSec);
            }
        }
        else if (!nowIdle && _isIdle)
        {
   // 刚恢复使用
            if (!_targetIdle)
            {
                Raise(ctx => ctx.Output["seconds"] = idleSec);
            }
        }

        _isIdle = nowIdle;
    }

    private static int GetIdleSeconds()
    {
        try
        {
            var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (GetLastInputInfo(ref li))
            {
                int tick = Environment.TickCount;
                int idleMs = unchecked(tick - (int)li.dwTime);
                if (idleMs < 0) idleMs = 0;
                return idleMs / 1000;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    public override void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        base.Dispose();
    }
}
