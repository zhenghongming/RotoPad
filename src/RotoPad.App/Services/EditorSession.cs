using System;
using System.Threading.Tasks;

namespace RotoPad.App.Services;

/// <summary>
/// 一次编辑器保存会话的最小提交协议：应用候选 → 持久化 → 失败则回滚。
/// 简单/文本/组合编辑器共用它，避免各自的 try/catch 回滚流程再次分叉。
/// </summary>
public static class EditorSession
{
    public static async Task<(bool Saved, Exception? Error)> SaveAsync(
        Action applyCandidate, Func<Task<bool>>? persistAsync, Action rollback)
    {
        ArgumentNullException.ThrowIfNull(applyCandidate);
        ArgumentNullException.ThrowIfNull(rollback);

        applyCandidate();
        bool saved = true;
        Exception? error = null;
        try
        {
            if (persistAsync is not null)
            {
                saved = await persistAsync();
            }
        }
        catch (Exception ex)
        {
            saved = false;
            error = ex;
        }

        if (!saved) rollback();
        return (saved, error);
    }
}
