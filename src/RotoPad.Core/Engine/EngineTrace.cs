namespace RotoPad.Core.Engine;

/// <summary>
/// 引擎诊断输出（Core 不依赖 App，故用一个可被宿主接管的轻量 Sink）。
/// 宿主（App）在启动时把 Sink 接到自己的日志系统即可。
/// </summary>
public static class EngineTrace
{
    private static readonly System.Threading.AsyncLocal<System.Action<string>?> ScopedSink = new();

    public static System.Action<string>? Sink;

    public static void Log(string message) => (ScopedSink.Value ?? Sink)?.Invoke(message);

    public static void Warn(string message) => (ScopedSink.Value ?? Sink)?.Invoke("[WARN] " + message);

   /// <summary>
   /// 为当前异步执行流临时接管日志（编辑器调试运行使用），退出作用域自动恢复。
   /// 用 AsyncLocal 避免进程级静态 Sink 被临时替换后串入其它热键/定时动作的日志。
   /// </summary>
    public static IDisposable PushScope(System.Action<string> sink)
    {
        var scope = new Scope(sink);
        return scope;
    }

    private sealed class Scope : IDisposable
    {
        private readonly System.Action<string>? _previous;
        private bool _disposed;

        public Scope(System.Action<string> sink)
        {
            _previous = ScopedSink.Value;
            ScopedSink.Value = sink;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ScopedSink.Value = _previous;
        }
    }
}
