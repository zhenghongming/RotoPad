using System;
using System.IO;
using System.Threading.Tasks;
using RotoPad.Core.Models;
using RotoPad.Storage.Json;

namespace RotoPad.Tests;

/// <summary>
/// 动作页「显影」设置：ActionPage.HiddenGroups 的判定 / 写入逻辑与持久化往返。
/// 隐藏的动作页不出现在中键呼出的动作面板中（面板 VM 按此过滤分组标签与滚轮切换），
/// 但仍保留在「分组与动作管理」窗口中可正常编辑。
/// </summary>
public static class PageVisibilityTests
{
    public static async Task Run()
    {
        Console.WriteLine("动作页显影（HiddenGroups）:");

        var page = new ActionPage { Id = "global", Name = "全局" };
        page.Groups.Add("Tools");
        page.Groups.Add("后台任务");

   // 1) 默认全部可见（不配置即老行为）
        EngineSmokeTests.AssertEq("默认：命名分组可见", page.IsGroupHidden("Tools"), false);
        EngineSmokeTests.AssertEq("默认：默认分组可见", page.IsGroupHidden(null), false);
        EngineSmokeTests.AssertEq("默认：空名可见", page.IsGroupHidden("  "), false);
        EngineSmokeTests.AssertEq("默认：隐藏表为空", page.HiddenGroups.Count, 0);

   // 2) 隐藏指定页，其它页不受影响
        page.SetGroupHidden("后台任务", true);
        EngineSmokeTests.AssertEq("隐藏后判定为隐藏", page.IsGroupHidden("后台任务"), true);
        EngineSmokeTests.AssertEq("未隐藏页不受影响", page.IsGroupHidden("Tools"), false);

   // 3) 分组名匹配大小写不敏感（与面板 GroupTabs 过滤口径一致）
        page.SetGroupHidden("tools", true);
        EngineSmokeTests.AssertEq("大小写不敏感", page.IsGroupHidden("TOOLS"), true);

   // 4) 重复隐藏不产生重复记录
        page.SetGroupHidden("Tools", true);
        page.SetGroupHidden("Tools", true);
        EngineSmokeTests.AssertEq("重复隐藏不重复记录", page.HiddenGroups.Count, 2);

   // 5) 默认分组不可隐藏（面板至少要有默认页）
        page.SetGroupHidden(null, true);
        page.SetGroupHidden("", true);
        EngineSmokeTests.AssertEq("默认分组不可隐藏", page.HiddenGroups.Count, 2);
        EngineSmokeTests.AssertEq("默认分组始终可见", page.IsGroupHidden(null), false);

   // 6) 取消隐藏
        page.SetGroupHidden("后台任务", false);
        EngineSmokeTests.AssertEq("取消隐藏后可见", page.IsGroupHidden("后台任务"), false);
        EngineSmokeTests.AssertEq("取消隐藏后移除记录", page.HiddenGroups.Count, 1);

   // 7) 持久化往返：隐藏设置随动作页保存 / 加载
        string tmp = Path.GetTempFileName();
        try
        {
            await JsonFileStore.SaveAsync(tmp, page);
            var back = await JsonFileStore.LoadAsync<ActionPage>(tmp);
            EngineSmokeTests.Assert("显影设置反序列化非 null", back is not null);
            if (back is not null)
            {
                EngineSmokeTests.AssertEq("持久化：隐藏页记录数", back.HiddenGroups.Count, 1);
                EngineSmokeTests.AssertEq("持久化：隐藏状态保留", back.IsGroupHidden("tools"), true);
                EngineSmokeTests.AssertEq("持久化：可见页仍可见", back.IsGroupHidden("后台任务"), false);
            }
        }
        finally
        {
            try { File.Delete(tmp); } catch { /* 临时文件清理失败不影响断言 */ }
        }

   // 8) 旧配置兼容：JSON 无 HiddenGroups 字段 → 全部可见，且集合不为 null
        string legacyFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(legacyFile,
                "{\"Id\":\"global\",\"Name\":\"全局\",\"Scope\":\"global\",\"Groups\":[\"Tools\"],\"Actions\":[]}");
            var legacy = await JsonFileStore.LoadAsync<ActionPage>(legacyFile);
            EngineSmokeTests.Assert("旧配置加载非 null", legacy is not null);
            if (legacy is not null)
            {
                EngineSmokeTests.Assert("旧配置：隐藏表非 null", legacy.HiddenGroups is not null);
                EngineSmokeTests.AssertEq("旧配置：默认全部可见", legacy.IsGroupHidden("Tools"), false);
                legacy.SetGroupHidden("Tools", true);
                EngineSmokeTests.AssertEq("旧配置：仍可正常设置隐藏", legacy.IsGroupHidden("Tools"), true);
            }
        }
        finally
        {
            try { File.Delete(legacyFile); } catch { /* 同上 */ }
        }
    }
}
