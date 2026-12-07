namespace TonyaKit.Infrastructure.Clock;

/// <summary>
/// ファイルに書いた日時を「今の時刻」として返す時計(開発の環境だけで使う)。
/// 読むたびにファイルを見るので、テストが途中でファイルを書き換えれば、日付を進められる。
/// ファイルが無い・空・読めないときは、もとの時計(ふつうは本物の時計)の時刻を返す。
/// 返す時刻は、書き換えるまで止まったまま(ファイルの日時のまま)。
/// </summary>
internal sealed class FileTimeProvider(string path, TimeProvider fallback) : TimeProvider
{
    public string Path { get; } = path;

    public override DateTimeOffset GetUtcNow()
    {
        string text;
        try
        {
            text = File.ReadAllText(Path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 無い・書いている途中で開けない、など。本物の時計にする
            return fallback.GetUtcNow();
        }

        return DevelopmentClock.TryParse(text, out var now)
            ? now.ToUniversalTime()
            : fallback.GetUtcNow();
    }
}
