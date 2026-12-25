using System.Text.Encodings.Web;
using System.Text.Json;

namespace RotoPad.Core.Models;

/// <summary>
/// 单动作分享包序列化（纯逻辑、零 WPF 依赖、可单测）。
/// 复用与全工程一致的 JSON 选项（缩进 + 宽松转义），并依赖 ActionBase 上的
/// [JsonDerivedType] 自动注入 $type 实现 Simple/Combo/Text 多态往返。
/// </summary>
public static class ActionPackageSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

   /// <summary>把分享包序列化为格式化 JSON 字符串。</summary>
    public static string Serialize(ActionPackage package)
    {
        return JsonSerializer.Serialize(package, Options);
    }

   /// <summary>从 JSON 字符串反序列化分享包；解析失败返回 null。</summary>
    public static ActionPackage? Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ActionPackage>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
