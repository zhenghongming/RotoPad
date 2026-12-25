using System;
using System.Text;
using System.Threading;

namespace RotoPad.Core.Text;

/// <summary>
/// GBK / GB2312 / Shift_JIS 等代码页编码的注册，进程内只注册一次。
/// <para>
/// .NET 默认只带 UTF-8 / Latin1 / Unicode 等少数编码，其余要显式注册 <c>CodePagesEncodingProvider</c>。
/// 此前这个注册只挂在 <see cref="TextProcessOps"/> 的静态构造里，进程还没用到文本处理时，
/// 读写文件模块按名称取 <c>gbk</c> 会抛异常被吞掉，静默回退成 UTF-8——中文文件读出来是乱码却不报错。
/// 应用启动时调一次 <see cref="EnsureRegistered"/>，各处取编码前也各自兜底调用。
/// </para>
/// </summary>
public static class CodePagesEncodings
{
    private static int _registered;

   /// <summary>确保代码页编码已注册（可重复调用，只有第一次真正注册）。</summary>
    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }

   /// <summary>按名称取编码，取不到时返回 <paramref name="fallback"/>。</summary>
    public static Encoding GetEncoding(string? name, Encoding fallback)
    {
        EnsureRegistered();
        if (string.IsNullOrWhiteSpace(name))
        {
            return fallback;
        }

        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            return fallback;
        }
    }
}
