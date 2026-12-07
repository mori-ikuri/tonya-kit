using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TonyaKit.Application;
using TonyaKit.Infrastructure;
using TonyaKit.Infrastructure.Clock;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 時計を差し替える口(docs/phase-1.md 1-1 の手順2)。
/// 開発の環境で、構成の Clock:File にファイルの場所があるときだけ、ファイルの日時を「今の時刻」にする。
/// 開発の環境のほかでは、構成があっても差し替えない。
/// </summary>
public sealed class DevelopmentClockTests : IDisposable
{
    private static readonly DateTimeOffset RealNow = new(2026, 12, 7, 3, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"tonyakit-clock-{Guid.NewGuid():N}");

    public DevelopmentClockTests() => Directory.CreateDirectory(_directory);

    private string ClockFile => Path.Combine(_directory, "clock.txt");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact(DisplayName = "開発の環境で、構成に時計のファイルがあると、ファイルの日時が今の時刻になる(UTCで返す)")]
    public void Development_reads_now_from_the_clock_file()
    {
        File.WriteAllText(ClockFile, "2027-01-04T09:00:00+09:00\n");

        var clock = ResolveClock("Development", ClockFile);

        Assert.IsType<FileTimeProvider>(clock);
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero), clock.GetUtcNow());
        Assert.Equal(TimeSpan.Zero, clock.GetUtcNow().Offset);
    }

    [Fact(DisplayName = "読むたびにファイルを見るので、ファイルを書き換えると、日付を進められる")]
    public void Rewriting_the_file_moves_the_clock()
    {
        File.WriteAllText(ClockFile, "2027-01-04T09:00:00+09:00");
        var clock = ResolveClock("Development", ClockFile);
        var first = clock.GetUtcNow();

        File.WriteAllText(ClockFile, "2027-01-05T09:00:00+09:00");

        Assert.Equal(TimeSpan.FromDays(1), clock.GetUtcNow() - first);

        // 書き換えるまでは、止まったまま
        Assert.Equal(clock.GetUtcNow(), clock.GetUtcNow());
    }

    [Theory(DisplayName = "ファイルが空・読めない形のときは、本物の時計になる")]
    [InlineData("")]
    [InlineData("   \n")]
    [InlineData("あした")]
    [InlineData("2027-01-04")]
    [InlineData("2027-01-04T09:00:00")]
    [InlineData("2027/01/04 9:00")]
    public void Empty_or_unreadable_file_falls_back_to_the_real_clock(string content)
    {
        File.WriteAllText(ClockFile, content);
        var clock = new FileTimeProvider(ClockFile, new TestClock(RealNow));

        Assert.Equal(RealNow, clock.GetUtcNow());
    }

    [Fact(DisplayName = "ファイルが無いときは、本物の時計になる。あとからファイルを置くと、そこから効く")]
    public void Missing_file_falls_back_to_the_real_clock()
    {
        var clock = new FileTimeProvider(ClockFile, new TestClock(RealNow));

        Assert.Equal(RealNow, clock.GetUtcNow());

        File.WriteAllText(ClockFile, "2027-01-20T09:00:00+09:00");
        Assert.Equal(new DateTimeOffset(2027, 1, 20, 0, 0, 0, TimeSpan.Zero), clock.GetUtcNow());

        File.Delete(ClockFile);
        Assert.Equal(RealNow, clock.GetUtcNow());
    }

    [Fact(DisplayName = "フォルダごと無いときも、本物の時計になる")]
    public void Missing_directory_falls_back_to_the_real_clock()
    {
        var clock = new FileTimeProvider(Path.Combine(_directory, "nai", "clock.txt"), new TestClock(RealNow));

        Assert.Equal(RealNow, clock.GetUtcNow());
    }

    [Fact(DisplayName = "日時は、1行目だけを読み、ほかの時差で書いてあってもよい")]
    public void Reads_only_the_first_line_and_any_offset()
    {
        File.WriteAllText(ClockFile, "2027-01-04T00:00:00+00:00\r\nこの行は読まない\r\n");
        var clock = new FileTimeProvider(ClockFile, new TestClock(RealNow));

        Assert.Equal(new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero), clock.GetUtcNow());
    }

    [Theory(DisplayName = "開発の環境のほかでは、構成に時計のファイルがあっても、本物の時計のまま")]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Test")]
    public void Other_environments_ignore_the_clock_file(string environmentName)
    {
        File.WriteAllText(ClockFile, "2027-01-04T09:00:00+09:00");

        var clock = ResolveClock(environmentName, ClockFile);

        Assert.Same(TimeProvider.System, clock);
    }

    [Fact(DisplayName = "開発の環境でも、構成に時計のファイルがなければ、本物の時計のまま")]
    public void Development_without_the_setting_uses_the_real_clock()
    {
        var clock = ResolveClock("Development", clockFile: null);

        Assert.Same(TimeProvider.System, clock);
    }

    [Fact(DisplayName = "時計のファイルに書く形は、日本時間の時差つき")]
    public void Format_writes_japan_time_with_offset()
    {
        var text = DevelopmentClock.Format(new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal("2027-01-04T09:00:00+09:00", text);
        Assert.True(DevelopmentClock.TryParse(text, out var parsed));
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero), parsed);
    }

    /// <summary>アプリと同じ順で登録して(Application が本物の時計を入れたあとに、Infrastructure が差し替える)、時計を取り出す。</summary>
    private static TimeProvider ResolveClock(string environmentName, string? clockFile)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [DevelopmentClock.ConfigurationKey] = clockFile })
            .Build();

        var services = new ServiceCollection();
        services.AddTonyaKitApplication();
        services.AddTonyaKitClock(configuration, new FakeHostEnvironment(environmentName));

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<TimeProvider>();
    }
}
