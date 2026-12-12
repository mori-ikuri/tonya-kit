using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

/// <summary>
/// 記録の形(Domain の record)を、そのまま JSON にして、1つの列(jsonb)に持つための助け。
/// 注文書の取り込みの、読み取りの結果・下書き・直した所が使う。あとで中身でも探せるように、jsonb にする。
/// 種類(enum)は、数ではなく名前で書く(監査の記録の JSON と同じ書き方)。
/// </summary>
internal static class JsonColumn
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>値を JSON の文字にし、読むときに戻す変換。</summary>
    public static ValueConverter<T, string> Converter<T>() =>
        new(value => Serialize(value), json => Deserialize<T>(json));

    /// <summary>
    /// 変わったかどうかを、JSON の文字で比べる(record の中の並びは、中身では比べられないため)。
    /// 写し(保存の前と比べるためのもの)も、JSON を通して作る。
    /// </summary>
    public static ValueComparer<T> Comparer<T>() => new(
        (left, right) => Serialize(left) == Serialize(right),
        value => Serialize(value).GetHashCode(StringComparison.Ordinal),
        value => Deserialize<T>(Serialize(value)));

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)!;
}
