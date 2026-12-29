using System;
using System.Collections.Generic;
using System.Linq;

namespace RotoPad.Core.Models;

/// <summary>
/// 动作删除（移入回收站）后的引用清理：把配置里所有指向该动作的地方一起清掉，
/// 避免留下「悬空链接」——轮盘扇区空白、手势点了没反应、事件触发指向已不存在的动作等。
///
/// 纯 Core 逻辑（不碰文件/UI），便于离线测试；落盘与界面刷新由调用方负责。
/// 注意：只在**真正删除**动作时调用；新建动作被编辑器取消回滚时不该清（用户没绑定过）。
/// </summary>
public static class ActionReferenceCleaner
{
   /// <summary>清理结果（供调用方写日志 / 提示用户）。</summary>
    public sealed class Result
    {
   /// <summary>被清掉的轮盘槽位，形如 "内圈[3]"。</summary>
        public List<string> RadialSlots { get; } = new();

   /// <summary>被清掉的鼠标手势（手势键本身保留，值置空 → 界面显示「未绑定」）。</summary>
        public List<string> Gestures { get; } = new();

   /// <summary>被移除的悬浮按钮（内存态；调用方还需销毁对应窗口）。</summary>
        public List<FloatingButtonItem> FloatingButtons { get; } = new();

   /// <summary>被停用的事件触发规则 Id（保留条件，便于重新指定动作）。</summary>
        public List<string> DisabledEventTriggers { get; } = new();

   /// <summary>被停用的自动运行任务 Id（保留计划，便于重新指定动作）。</summary>
        public List<string> DisabledAutoRuns { get; } = new();

   /// <summary>被清空目标的文本指令（保留指令词，便于重新指定动作）。</summary>
        public List<string> ClearedTextCommands { get; } = new();

   /// <summary>从「最近使用」里移除的条目数。</summary>
        public int RecentIds { get; set; }

        public bool Changed =>
            RadialSlots.Count > 0 || Gestures.Count > 0 || FloatingButtons.Count > 0
            || DisabledEventTriggers.Count > 0 || DisabledAutoRuns.Count > 0
            || ClearedTextCommands.Count > 0 || RecentIds > 0;

   /// <summary>一行摘要，如「轮盘 2 处（内圈[3]、外圈[0]）、手势 1 个、事件触发 1 条」。</summary>
        public string Summary
        {
            get
            {
                if (!Changed) return "无引用需要清理";

                var parts = new List<string>();
                if (RadialSlots.Count > 0)
                    parts.Add($"轮盘 {RadialSlots.Count} 处（{string.Join("、", RadialSlots)}）");
                if (Gestures.Count > 0)
                    parts.Add($"手势 {Gestures.Count} 个（{string.Join("、", Gestures)}）");
                if (FloatingButtons.Count > 0)
                    parts.Add($"悬浮按钮 {FloatingButtons.Count} 个");
                if (DisabledEventTriggers.Count > 0)
                    parts.Add($"事件触发 {DisabledEventTriggers.Count} 条（已停用）");
                if (DisabledAutoRuns.Count > 0)
                    parts.Add($"自动运行 {DisabledAutoRuns.Count} 条（已停用）");
                if (ClearedTextCommands.Count > 0)
                    parts.Add($"文本指令 {ClearedTextCommands.Count} 条（已解除绑定）");
                if (RecentIds > 0)
                    parts.Add($"最近使用 {RecentIds} 条");
                return string.Join("、", parts);
            }
        }
    }

   /// <summary>清理单个动作的引用。</summary>
    public static Result Purge(AppConfig config, ActionBase action, bool includeRadialAndGestures = true)
        => Purge(config, new[] { action }, includeRadialAndGestures);

   /// <summary>
   /// 清理一批动作的引用（删除动作页时一次清多条）。
   /// includeRadialAndGestures=false 时保留配置里的轮盘与手势不动（用于窗口以草稿编辑轮盘/手势时，
   /// 轮盘/手势的清理改在草稿上单独执行，避免与草稿提交互相覆盖或污染取消语义）。
   /// </summary>
    public static Result Purge(AppConfig config, IEnumerable<ActionBase> actions, bool includeRadialAndGestures = true)
    {
        var result = new Result();
        if (config is null || actions is null) return result;

        var list = actions.Where(a => a is not null).ToList();
        if (list.Count == 0) return result;

        var ids = new HashSet<string>(
            list.Select(a => a.Id).Where(id => !string.IsNullOrEmpty(id)), StringComparer.Ordinal);
        if (ids.Count == 0) return result;

   // 事件触发的 ActionRef 允许写「动作名称」，所以名称也要参与匹配
        var names = new HashSet<string>(
            list.Select(a => a.Name).Where(n => !string.IsNullOrWhiteSpace(n)), StringComparer.OrdinalIgnoreCase);

        if (includeRadialAndGestures)
        {
            PurgeRadial(config.Radial, ids, result);
            PurgeGestures(config.MouseGestures, ids, result);
        }
        PurgeFloatingButtons(config, ids, result);
        PurgeEventTriggers(config, ids, names, result);
        PurgeAutoRuns(config, ids, names, result);
        PurgeTextCommands(config, ids, names, result);
        PurgeRecent(config, ids, result);

        return result;
    }

   /// <summary>直接清理指定轮盘配置（例如编辑窗口里的草稿）中指向这些动作 Id 的槽位与子动作。</summary>
    public static Result PurgeRadial(RadialMenuConfig? radial, IEnumerable<string> actionIds, Result? result = null)
    {
        result ??= new Result();
        if (radial is null || actionIds is null) return result;
        var ids = new HashSet<string>(actionIds.Where(id => !string.IsNullOrEmpty(id)), StringComparer.Ordinal);
        if (ids.Count == 0) return result;

        foreach (var (ring, map) in new (RadialRing Ring, Dictionary<int, string?>? Map)[]
                 {
                     (RadialRing.Inner, radial.Inner),
                     (RadialRing.Outer, radial.Outer),
                     (RadialRing.Extension, radial.Extension),
                     (RadialRing.Third, radial.Third)
                 })
        {
            if (map is null) continue;

            var hitKeys = map
                .Where(kv => kv.Value is not null && ids.Contains(kv.Value))
                .Select(kv => kv.Key)
                .ToList();

            foreach (int key in hitKeys)
            {
                map.Remove(key);
                radial.ClearSubActions(ring, key);
                result.RadialSlots.Add($"{RingName(ring)}[{key}]");
            }
        }

   // 子动作列表里指向已删动作的项一并移除（空列表删除键）
        if (radial.SubActions.Count > 0)
        {
            foreach (string key in radial.SubActions.Keys.ToList())
            {
                var list = radial.SubActions[key];
                if (list is null) { radial.SubActions.Remove(key); continue; }
                int removed = list.RemoveAll(id => !string.IsNullOrEmpty(id) && ids.Contains(id));
                if (removed > 0)
                {
                    result.RadialSlots.Add($"子动作({key})×{removed}");
                }
                if (list.Count == 0) radial.SubActions.Remove(key);
            }
        }

        return result;
    }

   /// <summary>直接清理指定鼠标手势配置（例如编辑窗口里的草稿）中指向这些动作 Id 的绑定（值置空保留键）。</summary>
    public static Result PurgeGestures(MouseGestureConfig? gesturesConfig, IEnumerable<string> actionIds, Result? result = null)
    {
        result ??= new Result();
        var gestures = gesturesConfig?.Gestures;
        if (gestures is null || actionIds is null) return result;
        var ids = new HashSet<string>(actionIds.Where(id => !string.IsNullOrEmpty(id)), StringComparer.Ordinal);
        if (ids.Count == 0) return result;

   // 手势键保留、值置空：用户还能在「鼠标手势」窗口里看到该手势，重新绑定即可
        foreach (string key in gestures
                     .Where(kv => kv.Value is not null && ids.Contains(kv.Value))
                     .Select(kv => kv.Key)
                     .ToList())
        {
            gestures[key] = null;
            result.Gestures.Add(key);
        }

        return result;
    }

    private static void PurgeFloatingButtons(AppConfig config, HashSet<string> ids, Result result)
    {
        var items = config.FloatingButtons?.Items;
        if (items is null) return;

        foreach (var item in items.Where(i => i is not null && ids.Contains(i.ActionId)).ToList())
        {
            items.Remove(item);
            result.FloatingButtons.Add(item);
        }
    }

    private static void PurgeEventTriggers(AppConfig config, HashSet<string> ids, HashSet<string> names, Result result)
    {
        if (config.EventTriggers is null) return;

        foreach (var rule in config.EventTriggers)
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.ActionRef)) continue;

   // ActionRef 可能是 Id，也可能是（不重复的）动作名称
            bool hit = ids.Contains(rule.ActionRef) || names.Contains(rule.ActionRef);
            if (!hit) continue;

            rule.ActionRef = null;
            rule.Enabled = false;   // 保留事件条件，重新指定动作后可一键启用
            result.DisabledEventTriggers.Add(rule.Id);
        }
    }

    private static void PurgeAutoRuns(AppConfig config, HashSet<string> ids, HashSet<string> names, Result result)
    {
        if (config.AutoRuns is null) return;

        foreach (var task in config.AutoRuns)
        {
            if (task is null || string.IsNullOrWhiteSpace(task.ActionRef)) continue;

            bool hit = ids.Contains(task.ActionRef) || names.Contains(task.ActionRef);
            if (!hit) continue;

            task.ActionRef = null;
            task.Enabled = false;   // 保留触发计划，避免用户重新配置动作
            result.DisabledAutoRuns.Add(task.Id);
        }
    }

    private static void PurgeTextCommands(AppConfig config, HashSet<string> ids, HashSet<string> names, Result result)
    {
        if (config.TextCommands is null) return;

        foreach (var command in config.TextCommands)
        {
            if (command is null || string.IsNullOrWhiteSpace(command.ActionRef)) continue;

            bool hit = ids.Contains(command.ActionRef) || names.Contains(command.ActionRef);
            if (!hit) continue;

            command.ActionRef = null;
            result.ClearedTextCommands.Add(string.IsNullOrWhiteSpace(command.Command) ? "(未命名指令)" : command.Command);
        }
    }

    private static void PurgeRecent(AppConfig config, HashSet<string> ids, Result result)
    {
        if (config.RecentActionIds is null) return;
        result.RecentIds = config.RecentActionIds.RemoveAll(id => ids.Contains(id));
    }

    private static string RingName(RadialRing ring) => ring switch
    {
        RadialRing.Inner => "内圈",
        RadialRing.Outer => "外圈",
        RadialRing.Third => "第三圈",
        _ => "扩展圈"
    };
}
