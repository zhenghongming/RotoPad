using System.Collections.Generic;

namespace RotoPad.Core.Engine;

/// <summary>
/// 模块元信息：编辑器据此自动生成工具箱分类与属性表单（使用）。
/// 仅建立占位，引擎/编辑器后续扩展。
/// </summary>
public class ModuleMeta
{
    public string Type { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string Category { get; set; } = "通用";

    public string? Description { get; set; }

   /// <summary>
   /// 是否容器步骤（可嵌套子步骤）：Group / If / Else / Each / Repeat 为 true。
   /// 编辑器据此允许向其 Children 添加子步骤。
   /// </summary>
    public bool IsContainer { get; set; }

   /// <summary>参数说明（编辑器属性面板的友好提示与默认值）。</summary>
    public List<ParamSpec> Params { get; set; } = new();
}

/// <summary>模块注册表（占位，后续承载自动发现）。</summary>
public interface IModuleRegistry
{
    void Register(ModuleMeta meta);

    IReadOnlyList<ModuleMeta> All { get; }

   /// <summary>按模块类型名取得元信息（未注册返回 null）。</summary>
    ModuleMeta? GetMeta(string type);

   /// <summary>注册可执行模块实例（引擎据此分发步骤）。</summary>
    void RegisterModule(IActionModule module);

   /// <summary>按类型名取得可执行模块实例（未注册返回 null）。</summary>
    IActionModule? GetModule(string type);
}

public class ModuleRegistry : IModuleRegistry
{
    private readonly List<ModuleMeta> _metas = new();
    private readonly Dictionary<string, ModuleMeta> _byType = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IActionModule> _instances = new(StringComparer.Ordinal);

    public IReadOnlyList<ModuleMeta> All => _metas;

    public void Register(ModuleMeta meta)
    {
        _metas.Add(meta);
        _byType[meta.Type] = meta;
    }

    public ModuleMeta? GetMeta(string type) =>
        _byType.TryGetValue(type, out var m) ? m : null;

    public void RegisterModule(IActionModule module)
    {
        _instances[module.Type] = module;
        if (!_byType.ContainsKey(module.Type))
        {
            _metas.Add(new ModuleMeta { Type = module.Type, DisplayName = module.Type });
        }
    }

    public IActionModule? GetModule(string type) =>
        _instances.TryGetValue(type, out var m) ? m : null;
}
