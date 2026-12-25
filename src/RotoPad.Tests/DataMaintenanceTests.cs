using System.Collections.Generic;
using System.IO;
using RotoPad.Core.Models;
using RotoPad.Storage.Json;
using RotoPad.Storage.Seed;

namespace RotoPad.Tests;

/// <summary>
/// （数据维护）离线测试：回收站条目多态序列化、动作页导出/导入往返。
/// 不涉及 WPF/WinForms，仅验证存储层格式（与 RecycleBinService / DataMaintenanceService 共用）。
/// </summary>
public static class DataMaintenanceTests
{
    public static void Run()
    {
        TestRecycledItemRoundtrip();
        TestPageExportImportRoundtrip();
    }

    private static void TestRecycledItemRoundtrip()
    {
        var list = new List<RecycledItem>
        {
            new RecycledItem
            {
                Action = new SimpleAction { Name = "回收站简单动作", Icon = "ico.png" },
                OriginalGroup = "分组1",
                OriginalPosition = 5,
                DeletedAt = new System.DateTime(2026, 1, 1, 12, 0, 0)
            },
            new RecycledItem
            {
                Action = new ComboAction { Name = "回收站组合动作" },
                OriginalGroup = null,
                OriginalPosition = null
            }
        };

        string tmp = Path.GetTempFileName();
        try
        {
            JsonFileStore.Save(tmp, list);
            var back = JsonFileStore.Load<List<RecycledItem>>(tmp);
            EngineSmokeTests.Assert("回收站条目反序列化非 null", back is not null);
            if (back is null) return;

            EngineSmokeTests.AssertEq("回收站条目数", back.Count, 2);

            var simple = back[0];
            EngineSmokeTests.AssertEq("动作名保持", simple.Action.Name, "回收站简单动作");
            EngineSmokeTests.AssertEq("来源分组保持", simple.OriginalGroup, "分组1");
            EngineSmokeTests.AssertEq("来源槽位保持", simple.OriginalPosition, 5);
            EngineSmokeTests.Assert("多态类型=简单动作", simple.Action is SimpleAction);

            var combo = back[1];
            EngineSmokeTests.AssertEq("组合动作名保持", combo.Action.Name, "回收站组合动作");
            EngineSmokeTests.Assert("多态类型=组合动作", combo.Action is ComboAction);
            EngineSmokeTests.Assert("默认分组(OriginalGroup=null)保持", combo.OriginalGroup is null);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    private static void TestPageExportImportRoundtrip()
    {
        var page = SeedData.CreateDefaultPage();
        page.Groups.Add("常用");
        page.Actions.Add(new SimpleAction { Name = "示例动作1", Group = "常用" });
        page.Actions.Add(new ComboAction { Name = "示例动作2", Group = "常用" });
        string tmp = Path.GetTempFileName();
        try
        {
   // 模拟 DataMaintenanceService.ExportPage
            JsonFileStore.Save(tmp, page);
   // 模拟 DataMaintenanceService.ImportPage
            var imported = JsonFileStore.Load<ActionPage>(tmp);

            EngineSmokeTests.Assert("导入动作页非 null", imported is not null);
            if (imported is null) return;

            EngineSmokeTests.AssertEq("导入动作数一致", imported.Actions.Count, page.Actions.Count);
            EngineSmokeTests.AssertEq("导入分组列表一致", imported.Groups.Count, page.Groups.Count);
            EngineSmokeTests.AssertEq("导入首动作名一致",
                imported.Actions[0].Name, page.Actions[0].Name);
        }
        finally
        {
            File.Delete(tmp);
        }
    }
}
