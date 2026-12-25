using RotoPad.Core.Text;

namespace RotoPad.Core.Models;

/// <summary>
/// 动作交互特征判定。
/// 面板 / 轮盘需要知道「这个动作是否会先弹列表再执行」——
/// 判定集中在这里，避免视图层散落 is SimpleAction &amp;&amp; Type == ... 的分支。
/// </summary>
public static class ActionTraits
{
   /// <summary>
   /// 是否为需要先展开列表的动作：
   /// - 文件夹列表：始终展开；
   /// - 文本列表（原「输入文本」）：仅当文本项多于 1 条时展开（；只有一条直接输入，保持旧行为）。
   /// </summary>
    public static bool IsExpandable(ActionBase? action)
    {
        if (action is not SimpleAction simple)
        {
            return false;
        }

        return simple.Simple.Type switch
        {
            SimpleActionType.OpenFolderList => true,
            SimpleActionType.SendText => TextListResolver.NeedsPicker(simple.Simple),
            _ => false
        };
    }
}
