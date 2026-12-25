using RotoPad.Core.Models;
using RotoPad.Storage.Json;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RotoPad.App.Services;

/// <summary>
/// 动作回收站：误删的动作暂存于此（持久化到 Data/recyclebin.json），
/// 可随时还原或永久删除。容量上限 200 条，超出丢弃最旧的。
/// <para>recyclebin.json 每次删除都会重写，崩溃或断电可能留下截断文件；加载时做保护式处理
/// （坏文件留底 → 尝试从备份快照恢复 → 回退为空），绝不让一个坏文件中断整个启动流程。</para>
/// </summary>
public class RecycleBinService
{
    private const int MaxItems = 200;

    private List<RecycledItem> _items = new();
    private readonly string _filePath;

    /// <summary><paramref name="dataDir"/> 仅供测试隔离；正常运行时为 Data 目录。</summary>
    public RecycleBinService(string? dataDir = null)
    {
        _filePath = Path.Combine(dataDir ?? AppDataLocations.DataDir, "recyclebin.json");
    }

    public IReadOnlyList<RecycledItem> Items => _items;

   /// <summary>最近一次加载遇到的异常情况（损坏留底 / 从快照恢复 / 回退为空）；正常时为 null。</summary>
    public string? LastLoadNotice { get; private set; }

    public void Load()
    {
        LastLoadNotice = null;
        var result = JsonFileStore.LoadProtectingCorrupt<List<RecycledItem>>(_filePath);
        switch (result.Status)
        {
            case JsonLoadStatus.Ok:
                _items = result.Value ?? new List<RecycledItem>();
                return;
            case JsonLoadStatus.Missing:
                _items = new List<RecycledItem>();
                return;
        }

   // 文件损坏：已改名留底，尝试从最近的快照恢复；都不行才按空回收站启动
        _items = new List<RecycledItem>();
        string kept = result.QuarantinedPath is not null
            ? $"损坏文件已留底为 {Path.GetFileName(result.QuarantinedPath)}"
            : "损坏文件未能改名留底（可能被占用）";

        string? snapshot = JsonFileStore.TryRestoreFromSnapshot<List<RecycledItem>>(
            AppDataLocations.BackupsDir, "recyclebin.json", _filePath);
        if (snapshot is not null)
        {
            var restored = JsonFileStore.Load<List<RecycledItem>>(_filePath);
            if (restored is not null)
            {
                _items = restored;
                LastLoadNotice = $"回收站文件已损坏，已从备份快照 {snapshot} 恢复；{kept}。";
                return;
            }
        }

        LastLoadNotice = $"回收站文件已损坏，且没有可用的备份快照，已按空回收站启动；{kept}。";
    }

    /// <summary>
    /// 在副本上裁剪并落盘，只有保存成功后 <see cref="_items"/> 才切换到新列表。
    /// 写盘失败（磁盘满、权限、占用）时内存状态保持原样，后续正常保存不会把半提交状态扩散出去。
    /// </summary>
    private void PersistAndCommit(List<RecycledItem> next)
    {
        if (next.Count > MaxItems)
        {
            next = next
                .OrderByDescending(x => x.DeletedAt)
                .Take(MaxItems)
                .ToList();
        }

        JsonFileStore.Save(_filePath, next);
        _items = next;
    }

   /// <summary>把动作移入回收站（按 Id 去重，避免同一动作重复入站）。</summary>
    public void Add(ActionBase action, string? group, int? position)
    {
        var next = _items.ToList();
        next.RemoveAll(x => x.Action.Id == action.Id);
        next.Add(new RecycledItem
        {
            Action = action,
            OriginalGroup = group,
            OriginalPosition = position
        });
        PersistAndCommit(next);
    }

   /// <summary>
    /// 批量移入回收站并只落盘一次。删除整个动作页这类场景必须用它：逐条 Add 时每条都重写一次文件，
    /// 中途 IO 出错就会出现「已从页面移除、却还没进回收站」的空档。
    /// </summary>
    public void AddRange(IEnumerable<(ActionBase Action, string? Group, int? Position)> entries)
    {
        var next = _items.ToList();
        foreach (var (action, group, position) in entries)
        {
            next.RemoveAll(x => x.Action.Id == action.Id);
            next.Add(new RecycledItem
            {
                Action = action,
                OriginalGroup = group,
                OriginalPosition = position
            });
        }

        PersistAndCommit(next);
    }

    public RecycledItem? Get(string id) => _items.FirstOrDefault(x => x.Action.Id == id);

   /// <summary>从回收站移除（还原或永久删除时调用）。</summary>
    public void Remove(string id)
    {
        var next = _items.Where(x => x.Action.Id != id).ToList();
        PersistAndCommit(next);
    }

    public void Clear()
    {
        PersistAndCommit(new List<RecycledItem>());
    }
}
