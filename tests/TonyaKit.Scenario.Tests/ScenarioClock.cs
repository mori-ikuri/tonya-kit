using TonyaKit.Infrastructure.Clock;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 筋書きのテストの時計。3つのアプリと開発の道具に、同じ時計のファイル(構成の Clock:File)を渡しておき、
/// このファイルを書き換えて、日付を決めたり進めたりする。決めた時刻からは、本物の時計と同じ速さで進む。
/// ファイルが無いときは、どのアプリも本物の時計を使う。
/// 時計を使う筋書きは、並べて走らせない(筋書きのテストは、1本ずつ順番に走る)。
/// ログインの期限も、アプリの時計で数える。時計を決めてからログインし、大きく進めたとき
/// (ログインの期限を過ぎたとき。既定は14日)は、ログインし直す。
/// </summary>
public sealed class ScenarioClock(string path)
{
    /// <summary>時計のファイルの場所。</summary>
    public string Path { get; } = path;

    /// <summary>いちばん新しく決めた時刻(そこから進んだ分は含まない)。決めていなければ null(本物の時計)。</summary>
    public DateTimeOffset? Now { get; private set; }

    /// <summary>時計を、決めた時刻にする。</summary>
    public void Set(DateTimeOffset now)
    {
        // 読む側が、書いている途中のファイルを読まないように、別の名前で書いてから置き換える
        var temporary = Path + ".writing";
        File.WriteAllText(temporary, DevelopmentClock.Format(now) + Environment.NewLine);
        File.Move(temporary, Path, overwrite: true);
        Now = now;
    }

    /// <summary>時計を、いちばん新しく決めた時刻から進める。先に <see cref="Set"/> で時刻を決めておく。</summary>
    public void Advance(TimeSpan by) =>
        Set((Now ?? throw new InvalidOperationException("先に、時計の時刻を決めてください。")) + by);

    /// <summary>時計を、本物の時計に戻す(ファイルを消す)。</summary>
    public void Reset()
    {
        File.Delete(Path);
        Now = null;
    }
}
