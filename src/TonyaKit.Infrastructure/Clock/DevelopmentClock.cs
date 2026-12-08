using System.Globalization;

namespace TonyaKit.Infrastructure.Clock;

/// <summary>
/// 開発の環境でだけ使える、時計を差し替える口の決まり。
/// 構成の <see cref="ConfigurationKey"/> に、ファイルの場所を入れると、そのファイルに書いた日時を「今の時刻」にする
/// (ファイルを書いた時から、本物の時計と同じ速さで進む。<see cref="FileTimeProvider"/>)。
/// ファイルの中身は、時差つきの日時を1行(例:2027-01-04T09:00:00+09:00)。
/// 開発の環境のほかでは、構成があっても差し替えない(本番で時刻を偽れないようにするため)。
/// </summary>
public static class DevelopmentClock
{
    /// <summary>時計のファイルの場所を入れる、構成の名前。</summary>
    public const string ConfigurationKey = "Clock:File";

    /// <summary>同じ構成を、環境変数で渡すときの名前。</summary>
    public const string EnvironmentVariable = "Clock__File";

    private static readonly TimeSpan JapanOffset = TimeSpan.FromHours(9);

    // 時差のない書き方は、どこの時刻か分からないので受け付けない
    private static readonly string[] Formats =
    [
        "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        "yyyy-MM-dd'T'HH:mmzzz",
    ];

    /// <summary>時計のファイルに書く形(日本時間。例:2027-01-04T09:00:00+09:00)にする。</summary>
    public static string Format(DateTimeOffset now) =>
        now.ToOffset(JapanOffset).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>時計のファイルの中身を読む。1行目だけを見る。読めなければ false。</summary>
    public static bool TryParse(string? text, out DateTimeOffset now)
    {
        now = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var firstLine = text.Split('\n', 2)[0].Trim();
        return DateTimeOffset.TryParseExact(
            firstLine, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out now);
    }
}
