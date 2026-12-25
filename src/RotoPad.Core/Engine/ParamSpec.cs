namespace RotoPad.Core.Engine;

/// <summary>
/// 模块参数说明：编辑器据此为属性面板生成友好的字段提示、默认值与必填标记。
/// 不强制校验——任意模块都允许自由增删参数（高级用法），这里只是“建议”。
/// </summary>
public class ParamSpec
{
   /// <summary>参数键（对应 Step.Params 的 key）。</summary>
    public string Key { get; set; } = string.Empty;

   /// <summary>友好显示名（中文标签）。</summary>
    public string Label { get; set; } = string.Empty;

   /// <summary>填写提示 / 取值示例。</summary>
    public string? Hint { get; set; }

   /// <summary>是否必填（仅作 UI 标记）。</summary>
    public bool Required { get; set; }

   /// <summary>默认值（点击“用建议参数填充”时写入）。</summary>
    public string? Default { get; set; }

   /// <summary>是否为长文本（多行 JSON / 脚本等）。编辑器会给出多行输入框与“展开编辑”按钮。</summary>
    public bool Multiline { get; set; }

   /// <summary>
   /// 展开编辑时使用哪种编辑器：空 = 普通多行文本框；
   /// <c>"csharp"</c> = 带行号与语法高亮的 C# 代码编辑器。
   /// </summary>
    public string Language { get; set; } = string.Empty;

   /// <summary>取值白名单（枚举型参数）。非空时组合编辑器将该参数渲染为下拉框，避免手填出错（如 operation / engine / buttons）。</summary>
    public List<string>? Options { get; set; }

   /// <summary>是否为布尔参数。非空时组合编辑器渲染为复选框（true/false），如 overwrite / append / clipboard。</summary>
    public bool IsBool { get; set; }
}
