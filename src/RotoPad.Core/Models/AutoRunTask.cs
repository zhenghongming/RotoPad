namespace RotoPad.Core.Models;

/// <summary>自动运行任务类型：启动后运行 / 定时运行（Cron）。</summary>
public enum AutoRunKind
{
   /// <summary>本工具启动后（可延时）运行一次。</summary>
    Startup = 0,
   /// <summary>按 Cron 表达式周期性运行。</summary>
    Scheduled = 1
}

/// <summary>
/// 自动运行任务（设计文档 §3.7 / §11.2）。
/// 持久化于 config.json 的 AppConfig.AutoRuns。
/// </summary>
public class AutoRunTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

   /// <summary>任务类型：启动后 / 定时。</summary>
    public AutoRunKind Kind { get; set; } = AutoRunKind.Startup;

   /// <summary>目标动作：动作 Id 或 不重复的动作名称（解析时先按 Id、再按名称匹配）。</summary>
    public string? ActionRef { get; set; }

   /// <summary>
   /// 传给动作的「运行参数」：组合动作里以变量 <c>params</c> 引用（<c>{params}</c>）；
   /// 「启动程序」类型的简单动作把它追加为命令行参数；其它类型的动作不使用。
   /// </summary>
    public string? Params { get; set; }

   /// <summary>运行前延时秒数。</summary>
    public int DelaySeconds { get; set; }

   /// <summary>限定主机名（Environment.MachineName）；为空表示不限。</summary>
    public string? LimitHost { get; set; }

   /// <summary>是否启用。</summary>
    public bool Enabled { get; set; } = true;

   /// <summary>仅 Startup 用：每次系统启动(登录)仅运行一次。以系统开机时刻为令牌持久化到 Data/autorun_bootstate.json；
   /// 同一次开机内重启程序不重复运行，重启电脑后令牌变化会再次运行。</summary>
    public bool OnlyOncePerBoot { get; set; }

   /// <summary>仅 Scheduled 用：六字段 Cron 表达式（秒 分 时 日 月 周几）。</summary>
    public string? Cron { get; set; }

   /// <summary>浅拷贝（字段均为值/字符串类型）。</summary>
    public AutoRunTask Clone() => new()
    {
        Id = Id,
        Kind = Kind,
        ActionRef = ActionRef,
        Params = Params,
        DelaySeconds = DelaySeconds,
        LimitHost = LimitHost,
        Enabled = Enabled,
        OnlyOncePerBoot = OnlyOncePerBoot,
        Cron = Cron,
    };
}
