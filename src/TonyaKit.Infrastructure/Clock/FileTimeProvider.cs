namespace TonyaKit.Infrastructure.Clock;

/// <summary>
/// ファイルに書いた日時を「今の時刻」にする時計(開発の環境だけで使う)。
/// ファイルを書いた(書き換えた)時刻に、ファイルの日時だったものとして、そこから本物の時計と同じ速さで進める。
/// 止めたままにしないのは、続けて作った伝票や記録の時刻(と、時刻順に並ぶ主キー)の順番を、本物と同じに保つため。
/// 読むたびにファイルを見るので、テストが途中でファイルを書き換えれば、日付を進められる。
/// ファイルが無い・空・読めないときは、本物の時計の時刻を返す。
/// </summary>
internal sealed class FileTimeProvider(string path, TimeProvider realClock) : TimeProvider
{
    public string Path { get; } = path;

    public override DateTimeOffset GetUtcNow()
    {
        var realNow = realClock.GetUtcNow();

        string text;
        DateTime writtenAtUtc;
        try
        {
            text = File.ReadAllText(Path);

            var file = new FileInfo(Path);
            if (!file.Exists)
            {
                return realNow;
            }

            writtenAtUtc = file.LastWriteTimeUtc;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 無い・書いている途中で開けない、など。本物の時計にする
            return realNow;
        }

        if (!DevelopmentClock.TryParse(text, out var setTo))
        {
            return realNow;
        }

        // ファイルを書いてから過ぎた分だけ進める(ファイルの時刻が、本物の時計より先になっていても、戻しはしない)
        var elapsed = realNow - new DateTimeOffset(writtenAtUtc, TimeSpan.Zero);
        return (setTo + (elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero)).ToUniversalTime();
    }
}
