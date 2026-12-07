using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.MasterData;
using TonyaKit.Domain;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 会社の設定(docs/phase-1.md 1-1 の手順4)。管理者だけが変えられる。
/// 保存は、読み出しの版つき(画面を開いてから、ほかの人が更新していたら、ぶつかる)。
/// 会社の設定は、DBの側でも1行だけ(2人が同じ時に初めて保存しても、2行にならない)。
/// </summary>
public sealed class CompanySettingsTests : IAsyncLifetime
{
    internal static readonly Actor Admin = new(Guid.CreateVersion7(), "管理者(見本)", [UserRole.Admin]);

    private static readonly Actor OfficeClerk = new(Guid.CreateVersion7(), "事務(見本)", [UserRole.Office]);

    private readonly TestApp _app = new();

    private CompanySettingsService Settings => _app.Get<CompanySettingsService>();

    public Task InitializeAsync() => _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "見本の会社の設定は、会社名・住所・電話・登録番号・端数処理(切り捨て)を持つ")]
    public async Task Sample_settings_have_all_items()
    {
        var detail = await Settings.FindAsync();

        Assert.NotNull(detail);
        Assert.Equal("株式会社みなも商会", detail.CompanyName);
        Assert.Equal("〒000-0000 架空県みなも市港町1-2-3", detail.Address);
        Assert.Equal("000-0000-0000", detail.Phone);
        Assert.Equal("T0000000000001", detail.RegistrationNumber);
        Assert.Equal(RoundingMode.Floor, detail.RoundingMode);
    }

    [Fact(DisplayName = "管理者は、会社の設定を変えられる。画面の上の会社名も変わる")]
    public async Task Admin_can_change_the_settings()
    {
        var opened = await Settings.FindAsync();
        Assert.NotNull(opened);

        var saved = await Settings.SaveAsync(ChangedFrom(opened), Admin);

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.NotEqual(opened.Version, saved.Value.Version);

        var reloaded = await Settings.FindAsync();
        Assert.NotNull(reloaded);
        Assert.Equal("株式会社みなも商事", reloaded.CompanyName);
        Assert.Equal("〒000-0000 架空県みなも市本町4-5-6", reloaded.Address);
        Assert.Equal("000-1111-2222", reloaded.Phone);
        Assert.Equal("T0000000000002", reloaded.RegistrationNumber);
        Assert.Equal(RoundingMode.HalfUp, reloaded.RoundingMode);
        Assert.Equal(saved.Value.Version, reloaded.Version);
        Assert.Equal("株式会社みなも商事", (await _app.MasterData.FindCompanyProfileAsync())?.CompanyName);
    }

    [Fact(DisplayName = "管理者でなければ、会社の設定を変えられない(何も変わらない)")]
    public async Task Non_admin_cannot_change_the_settings()
    {
        var opened = await Settings.FindAsync();
        Assert.NotNull(opened);

        var saved = await Settings.SaveAsync(ChangedFrom(opened), OfficeClerk);

        Assert.Equal(ApplicationErrors.AdminOnly, saved.Error);
        Assert.Equal(opened, await Settings.FindAsync());
    }

    [Fact(DisplayName = "更新のぶつかり:同じ版で開いた2つの画面の、あとから保存したほうは「ぶつかった」になる")]
    public async Task Stale_version_is_a_conflict()
    {
        var first = await Settings.FindAsync();
        var second = await Settings.FindAsync();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.Version, second.Version);

        var firstSaved = await Settings.SaveAsync(ChangedFrom(first), Admin);
        var secondSaved = await Settings.SaveAsync(
            new CompanySettingsUpdate(
                second.Version, "株式会社あとから", second.Address, second.Phone, second.RegistrationNumber, RoundingMode.Ceiling),
            Admin);

        Assert.True(firstSaved.IsSuccess);
        Assert.Equal(ApplicationErrors.Conflict, secondSaved.Error);

        // 先に保存したほうの中身のまま
        var current = await Settings.FindAsync();
        Assert.NotNull(current);
        Assert.Equal("株式会社みなも商事", current.CompanyName);
        Assert.Equal(RoundingMode.HalfUp, current.RoundingMode);
    }

    [Fact(DisplayName = "保存のあとに返る新しい版で、同じ画面から続けて保存できる")]
    public async Task Saving_again_with_the_returned_version_works()
    {
        var opened = await Settings.FindAsync();
        Assert.NotNull(opened);

        var first = await Settings.SaveAsync(ChangedFrom(opened), Admin);
        var second = await Settings.SaveAsync(
            ChangedFrom(opened) with { Version = first.Value.Version, CompanyName = "株式会社みなも商会" },
            Admin);

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal("株式会社みなも商会", (await Settings.FindAsync())?.CompanyName);
    }

    [Theory(DisplayName = "決まりに反する中身は、保存しない(会社名が空・登録番号の形が違う)")]
    [InlineData("", "T0000000000001", "master_data.name_required")]
    [InlineData("株式会社みなも商会", "T00000000000001", "company_settings.invalid_registration_number")]
    [InlineData("株式会社みなも商会", "1234567890123", "company_settings.invalid_registration_number")]
    public async Task Invalid_settings_are_not_saved(string companyName, string registrationNumber, string expectedCode)
    {
        var opened = await Settings.FindAsync();
        Assert.NotNull(opened);

        var saved = await Settings.SaveAsync(
            new CompanySettingsUpdate(
                opened.Version, companyName, opened.Address, opened.Phone, registrationNumber, opened.RoundingMode),
            Admin);

        Assert.Equal(expectedCode, saved.Error?.Code);
        Assert.Equal(opened, await Settings.FindAsync());
    }

    [Fact(DisplayName = "会社の設定がまだ無いとき(開発の環境のほか)は、版なしで保存すると作る。2回目の版なしは、ぶつかる")]
    public async Task Settings_are_created_when_missing()
    {
        await using var production = new TestApp(environmentName: "Production");
        await production.PrepareDatabaseAsync();
        var settings = production.Get<CompanySettingsService>();
        Assert.Null(await settings.FindAsync());

        var created = await settings.SaveAsync(
            new CompanySettingsUpdate(null, "株式会社みなも商会", null, null, null, RoundingMode.Floor), Admin);
        var again = await settings.SaveAsync(
            new CompanySettingsUpdate(null, "株式会社べつの名前", null, null, null, RoundingMode.Floor), Admin);

        Assert.True(created.IsSuccess, created.Error?.Message);
        Assert.Equal(ApplicationErrors.Conflict, again.Error);
        var detail = await settings.FindAsync();
        Assert.NotNull(detail);
        Assert.Equal("株式会社みなも商会", detail.CompanyName);
        Assert.Null(detail.RegistrationNumber);
        Assert.Equal(created.Value.Version, detail.Version);
    }

    [Fact(DisplayName = "会社の設定がまだ無いときに、2人が同じ時に初めて保存すると、あとの人は「ぶつかった」になり、1行だけ残る")]
    public async Task Concurrent_first_saves_keep_a_single_row()
    {
        await using var production = new TestApp(environmentName: "Production");
        await production.PrepareDatabaseAsync();
        var factory = production.Get<IUnitOfWorkFactory>();

        // 2人が、同じ時に「まだ無い」と読み、それぞれ作って保存する(ユースケースの中の、読んでから保存するまでの間)
        await using var first = factory.Begin();
        await using var second = factory.Begin();
        Assert.Null(await first.CompanySettings.FindAsync());
        Assert.Null(await second.CompanySettings.FindAsync());
        first.CompanySettings.Add(NewSettings("株式会社さきに"));
        second.CompanySettings.Add(NewSettings("株式会社あとから"));

        Assert.True((await first.SaveChangesAsync()).IsSuccess);
        var late = await second.SaveChangesAsync();

        // あとの人の保存は、DBの決まり(1行だけ)が断り、「ぶつかった」になる。先の人の中身だけが残る
        Assert.Equal(ApplicationErrors.Conflict, late.Error);
        Assert.Equal(["株式会社さきに"], await production.QueryStringsAsync("SELECT company_name FROM company_settings"));
    }

    [Fact(DisplayName = "会社の設定がまだ無いときに、何人かが同じ時に版なしで保存しても、通るのは1人だけで、ほかは「ぶつかった」になる(行と監査の記録は1つ)")]
    public async Task Concurrent_first_saves_through_the_service_let_only_one_through()
    {
        await using var production = new TestApp(environmentName: "Production");
        await production.PrepareDatabaseAsync();
        var settings = production.Get<CompanySettingsService>();

        var saves = await Task.WhenAll(Enumerable.Range(1, 4).Select(number => settings.SaveAsync(
            new CompanySettingsUpdate(null, $"株式会社みなも{number}", null, null, null, RoundingMode.Floor), Admin)));

        // 先に読んだか、先に保存したかによらず、通るのは1人だけ
        var succeeded = Assert.Single(saves, saved => saved.IsSuccess);
        Assert.All(saves.Where(saved => saved.IsFailure), saved => Assert.Equal(ApplicationErrors.Conflict, saved.Error));

        var detail = await settings.FindAsync();
        Assert.NotNull(detail);
        Assert.Equal(succeeded.Value.Version, detail.Version);
        Assert.Equal(["1"], await production.QueryStringsAsync("SELECT count(*)::text FROM company_settings"));
        Assert.Equal(
            ["Create"],
            await production.QueryStringsAsync("SELECT action FROM audit_logs WHERE target_type = 'CompanySettings'"));
    }

    [Fact(DisplayName = "DBに直接つないでも、会社の設定の2行目は入らない")]
    public async Task Database_rejects_a_second_row()
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(
            """
            INSERT INTO company_settings (id, company_name, rounding_mode)
            VALUES (gen_random_uuid(), '株式会社ふたつめ', 'Floor')
            """));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
        Assert.Equal(CompanySettingsConfiguration.SingleRowIndexName, exception.ConstraintName);
        Assert.Equal(["1"], await _app.QueryStringsAsync("SELECT count(*)::text FROM company_settings"));
    }

    private static CompanySettings NewSettings(string companyName) =>
        CompanySettings.Create(
            Guid.CreateVersion7(), new CompanySettingsInput(companyName, null, null, null, RoundingMode.Floor)).Value;

    private static CompanySettingsUpdate ChangedFrom(CompanySettingsDetail opened) => new(
        opened.Version,
        "株式会社みなも商事",
        "〒000-0000 架空県みなも市本町4-5-6",
        "000-1111-2222",
        "T0000000000002",
        RoundingMode.HalfUp);
}
