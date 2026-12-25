using RotoPad.Core.Models;

namespace RotoPad.Core.Text;

/// <summary>
/// 文本注入策略：决定一段文本该「逐字键入」还是「剪贴板粘贴」。
///
/// 背景：逐字键入是每字符一次 <c>SendInput</c> + 10ms 间隔（见 KeyboardSimulator），
/// 100 字就要 1 秒；剪贴板粘贴是「写剪贴板 → Ctrl+V → 还原」，与长度无关（约 200~400ms）。
/// 因此长文本默认走粘贴，短文本仍逐字键入（避免为几个字去动用户剪贴板）。
///
/// 这里只放纯判定逻辑，不碰 Win32/WPF，便于离线测试。
/// </summary>
public static class TextInputPolicy
{
   /// <summary>
   /// 自动模式下改用剪贴板粘贴的长度阈值（字符数）。
   /// 24 字 × 10ms ≈ 240ms，与一次粘贴的固定开销相当 —— 再长就明显是粘贴更快。
   /// </summary>
    public const int AutoPasteThreshold = 24;

   /// <summary>
   /// 判定是否走剪贴板粘贴。
   /// <list type="bullet">
   /// <item>Paste → 恒 true（文本为空时也返回 false，没有内容可粘）。</item>
   /// <item>Type → 恒 false。</item>
   /// <item>Auto → 长度 ≥ <see cref="AutoPasteThreshold"/> 才粘贴；含换行的多行文本一律粘贴
   /// （换行逐字键入要发 VK_RETURN，某些编辑器会把连续回车吃成一次）。</item>
   /// </list>
   /// </summary>
    public static bool ShouldPaste(TextInputMode mode, string? payload)
    {
        if (string.IsNullOrEmpty(payload))
        {
            return false;
        }

        return mode switch
        {
            TextInputMode.Paste => true,
            TextInputMode.Type => false,
            _ => payload.Length >= AutoPasteThreshold
                 || payload.Contains('\n', System.StringComparison.Ordinal),
        };
    }

   /// <summary>
   /// 粘贴后等待目标程序读走剪贴板的时间（毫秒）。
   /// 关键：<c>SendInput</c> 只是把 Ctrl+V 排进目标队列，目标可能还没真正读取剪贴板；
   /// 立刻还原旧内容会让目标粘出旧文本（历史 bug）。文本越长、目标越忙，需要等得越久。
   /// </summary>
    public static int PasteSettleDelayMs(int payloadLength)
    {
   // 150ms 起步，每 200 字 +50ms，上限 600ms（避免用户觉得"卡住"）。
        int extra = (int)System.Math.Min(450, payloadLength / 200 * 50);
        return 150 + extra;
    }
}
