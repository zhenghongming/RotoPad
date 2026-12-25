using System;
using System.Collections.Generic;

namespace RotoPad.Core.Models;

/// <summary>
/// 动作页：一组动作的集合，可绑定到某个进程（支持按进程绑定上下文面板）。
/// </summary>
public class ActionPage
{
    public string Id { get; set; } = System.Guid.NewGuid().ToString();

    public string Name { get; set; } = "全局";

   /// <summary>"global" 或进程名（如 "notepad.exe"）。</summary>
    public string Scope { get; set; } = "global";

   /// <summary>
   /// 扩展模式入口热键（如 "Ctrl+Alt+Space"）。按下后进入本页的扩展模式（不弹面板），
   /// 随后再按某个动作的「位置键」即可直接执行该动作；Esc 或超时退出。可空。
   /// </summary>
    public string? ExtendedHotkey { get; set; }

   /// <summary>
   /// 面板内的有序命名分组列表（不含“默认”分组）。
   /// 为空表示面板只有“默认”一个分组。动作通过 <see cref="ActionBase.Group"/> 关联到其中一项；
   /// <see cref="ActionBase.Group"/> 为 null/空的动作归入“默认”分组。
   /// </summary>
    public List<string> Groups { get; set; } = new();

   /// <summary>
   /// 已隐藏的动作页（分组）名称列表。隐藏的动作页**不会**出现在中键呼出的动作面板中
   /// （分组标签、滚轮切换、右键菜单均跳过），但仍保留在「分组与动作管理」窗口中可正常编辑。
   /// 适合放置自动运行 / 定时触发 / 被其它动作调用的“幕后”动作，避免占用面板格子。
   /// 默认分组不支持隐藏（面板至少要有默认页）。旧配置无此字段时按空列表处理。
   /// </summary>
    public List<string> HiddenGroups { get; set; } = new();

    public List<ActionBase> Actions { get; set; } = new();

   /// <summary>
   /// 判断指定分组（null/空 = 默认分组）是否处于隐藏状态。默认分组永远可见。
   /// </summary>
    public bool IsGroupHidden(string? groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName)) return false;
        var list = HiddenGroups;
        if (list is null || list.Count == 0) return false;
        foreach (var g in list)
        {
            if (string.Equals(g, groupName, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

   /// <summary>
   /// 设置指定分组（null/空 = 默认分组）的显影状态。默认分组不可隐藏，传入空名将被忽略。
   /// </summary>
    public void SetGroupHidden(string? groupName, bool hidden)
    {
        if (string.IsNullOrWhiteSpace(groupName)) return;
        HiddenGroups ??= new List<string>();
   // 先清掉同名旧记录（可能大小写不一致），避免重复项堆积
        HiddenGroups.RemoveAll(g => string.Equals(g, groupName, StringComparison.OrdinalIgnoreCase));
        if (hidden) HiddenGroups.Add(groupName!);
    }
}
