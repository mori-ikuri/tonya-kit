namespace TonyaKit.Integration.Tests;

/// <summary>テスト用の時計(手書きの見本)。決めた時刻を返し、進めることもできる。</summary>
internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
