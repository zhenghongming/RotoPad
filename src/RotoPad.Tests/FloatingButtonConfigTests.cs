using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using RotoPad.Core.Models;
using RotoPad.Storage.Json;

namespace RotoPad.Tests;

/// <summary>
/// 悬浮按钮配置序列化往返测试。
/// 验证 AppConfig.FloatingButtons 默认非空，以及 FloatingButtonItem 各字段（绑定动作 /
/// 坐标 / 绑定进程 / 尺寸 / 标签开关）经 JsonFileStore 完整还原。
/// 注意：FloatingButtonConfig.Items 标记为 [JsonIgnore]（临时功能不持久化），
/// 因此 AppConfig 整体往返后 Items 应为空，字段级往返测试改为直接序列化 List&lt;FloatingButtonItem&gt;。
/// </summary>
internal static class FloatingButtonConfigTests
{
    public static async Task Run()
    {
        Console.WriteLine("FloatingButtonConfig:");

   // 1) 默认配置：FloatingButtons 段非空、默认启用。
        var cfg = new AppConfig();
        EngineSmokeTests.Assert("默认 FloatingButtons 非空", cfg.FloatingButtons is not null);
        if (cfg.FloatingButtons is null) return;
        EngineSmokeTests.Assert("默认 FloatingButtons 启用", cfg.FloatingButtons.Enabled);
        EngineSmokeTests.AssertEq("默认 Items 为空", cfg.FloatingButtons.Items.Count, 0);

   // 2) 悬浮按钮为“运行时临时功能”，不应持久化到 config.json。
   //    添加到内存 Items 后随 AppConfig 整体往返，Items 必须为 0（重启不恢复）。
        cfg.FloatingButtons.Items.Add(new FloatingButtonItem
        {
            Id = "fb-1",
            ActionId = "action-42",
            X = 123.5,
            Y = 456.25,
            BoundProcess = "notepad",
            Size = 64,
            ShowLabel = true
        });

        string tmp = Path.GetTempFileName();
        try
        {
            await JsonFileStore.SaveAsync(tmp, cfg);
            var back = await JsonFileStore.LoadAsync<AppConfig>(tmp);
            EngineSmokeTests.Assert("反序列化非空", back is not null);
            if (back is null) return;

            var fb = back.FloatingButtons;
            EngineSmokeTests.Assert("往返后 FloatingButtons 非空", fb is not null);
            if (fb is null) return;
            EngineSmokeTests.Assert("往返后启用保持", fb.Enabled);
   // 关键：临时功能 Items 不写盘，重启后清空。
            EngineSmokeTests.AssertEq("临时功能 Items 往返后清空", fb.Items.Count, 0);

   // 3) FloatingButtonItem 各字段序列化正确性：直接序列化列表验证，避免被 [JsonIgnore] 影响。
            var items = new List<FloatingButtonItem>
            {
                new FloatingButtonItem
                {
                    Id = "fb-a",
                    ActionId = "a1",
                    X = 123.5,
                    Y = 456.25,
                    BoundProcess = "notepad",
                    Size = 64,
                    ShowLabel = true
                },
                new FloatingButtonItem { Id = "fb-b", ActionId = "a2", X = 10, Y = 20 }
            };
            await JsonFileStore.SaveAsync(tmp, items);
            var backList = await JsonFileStore.LoadAsync<List<FloatingButtonItem>>(tmp);
            EngineSmokeTests.Assert("列表反序列化非空", backList is not null);
            if (backList is null) return;

            EngineSmokeTests.AssertEq("列表数量保持", backList.Count, 2);
            var it = backList[0];
            EngineSmokeTests.AssertEq("Id 保持", it.Id, "fb-a");
            EngineSmokeTests.AssertEq("ActionId 保持", it.ActionId, "a1");
            EngineSmokeTests.Assert("X 保持", Math.Abs(it.X - 123.5) < 1e-6);
            EngineSmokeTests.Assert("Y 保持", Math.Abs(it.Y - 456.25) < 1e-6);
            EngineSmokeTests.AssertEq("BoundProcess 保持", it.BoundProcess, "notepad");
            EngineSmokeTests.Assert("Size 保持", Math.Abs(it.Size - 64) < 1e-6);
            EngineSmokeTests.Assert("ShowLabel 保持", it.ShowLabel);
            EngineSmokeTests.Assert("未绑定进程项 BoundProcess 为 null", backList[1].BoundProcess is null);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
