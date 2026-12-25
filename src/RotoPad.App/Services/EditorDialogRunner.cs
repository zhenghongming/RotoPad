using System;
using System.Windows;
using RotoPad.App.Infrastructure;

namespace RotoPad.App.Services;

/// <summary>
/// 三个动作编辑器共用的窗口生命周期：临时置顶 → 单实例注册 → ShowDialog →
/// 新建取消/失败回滚。编辑器内容与持久化仍由各自 VM 的 EditorSession 负责。
/// </summary>
public static class EditorDialogRunner
{
    public static bool Show(
        Window win,
        Func<bool> wasSaved,
        bool isNew,
        Action rollbackNew,
        bool nested,
        Func<Window, bool, bool> register,
        Func<Window?> getActiveSecondaryWindow,
        string kind,
        string actionName)
    {
        Logger.Info($"打开{kind}编辑器：{actionName}（isNew={isNew}）");
        try
        {
            TransientTopmost.Apply(win, nested ? getActiveSecondaryWindow() : null);
            if (!register(win, nested))
            {
                if (isNew)
                {
                    rollbackNew();
                    Logger.Info($"新建{kind}因单实例守卫拦截而回滚（已从页面移除）");
                }

                return false;
            }

            bool? result = win.ShowDialog();
            Logger.Info($"{kind}编辑器：ShowDialog 返回 {result}（WasSaved={wasSaved()}）");
            if (result == true && wasSaved())
            {
                Logger.Info($"已保存{kind}：{actionName}");
            }
            else if (isNew)
            {
                rollbackNew();
                Logger.Info($"已取消新建{kind}（已从页面移除）");
            }

            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, $"打开{kind}编辑器失败");
            if (isNew)
            {
                rollbackNew();
                Logger.Info($"新建{kind}因异常回滚（已从页面移除）");
            }

            return false;
        }
    }
}
