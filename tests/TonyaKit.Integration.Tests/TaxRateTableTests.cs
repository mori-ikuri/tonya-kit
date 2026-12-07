using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TonyaKit.Application.Tax;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 税率の表は、DBに持つ(docs/phase-1.md 1-1 の手順3)。
/// 標準10%・軽減8%(どちらも 2019-10-01 から)は、法で決まった値なので、見本データではなく、
/// どの環境(本番も)でも、マイグレーション InsertStatutoryTaxRates で入れる。
/// </summary>
public sealed class TaxRateTableTests : IAsyncLifetime
{
    // 見本データの入らない環境で確かめる(税率の表が、マイグレーションだけで入ることを見るため)
    private readonly TestApp _app = new(environmentName: "Production");

    public Task InitializeAsync() => _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "見本データの入らない環境(本番)でも、DBの準備だけで、税率の表に標準10%と軽減8%が入る")]
    public async Task Statutory_rates_are_in_every_environment()
    {
        var table = await _app.Get<ITaxRateQueries>().LoadTableAsync();

        var rates = table.Rates
            .OrderBy(rate => rate.TaxCategory)
            .Select(rate => (rate.TaxCategory, rate.EffectiveFrom, rate.Percent))
            .ToList();
        Assert.Equal(
            [
                (TaxCategory.Standard, new DateOnly(2019, 10, 1), 10m),
                (TaxCategory.Reduced, new DateOnly(2019, 10, 1), 8m),
            ],
            rates);
    }

    [Fact(DisplayName = "DBから読んだ税率の表が、日付を渡すと、その日の税率を返す")]
    public async Task Table_from_the_database_answers_the_rate_of_the_day()
    {
        var table = await _app.Get<ITaxRateQueries>().LoadTableAsync();

        Assert.Equal(10m, table.RateOn(TaxCategory.Standard, new DateOnly(2027, 1, 4)).Value.Percent);
        Assert.Equal(8m, table.RateOn(TaxCategory.Reduced, new DateOnly(2027, 1, 4)).Value.Percent);
        Assert.Equal(new DateOnly(2019, 10, 1), table.RateOn(TaxCategory.Reduced, new DateOnly(2019, 10, 1)).Value.EffectiveFrom);
        Assert.Equal(TaxErrors.RateNotFound, table.RateOn(TaxCategory.Standard, new DateOnly(2019, 9, 30)).Error);
    }

    [Fact(DisplayName = "DBも、同じ区分・同じ開始日の税率を2つは入れさせない")]
    public async Task Database_rejects_a_duplicate_category_and_start_date()
    {
        await using var db = _app.CreateDbContext();
        db.TaxRates.Add(TaxRate.Create(Guid.CreateVersion7(), TaxCategory.Standard, new DateOnly(2019, 10, 1), 8m).Value);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact(DisplayName = "DBの準備を2回しても、税率の行は増えない")]
    public async Task Seeding_twice_adds_no_tax_rates()
    {
        await _app.PrepareDatabaseAsync();

        var table = await _app.Get<ITaxRateQueries>().LoadTableAsync();
        Assert.Equal(2, table.Rates.Count);
    }

    [Fact(DisplayName = "見本データで税率を入れていた開発のDBに当てても、税率の行は2つのまま(前からある行を残す)")]
    public async Task Migration_keeps_the_rates_that_sample_data_had_added()
    {
        // 税率を見本データで入れていたころの開発のDBを作る。税率のマイグレーションの1つ前まで当て、
        // そのころの見本データと同じ2行を入れておく(Id は、マイグレーションが入れる行と違う)
        await using var app = new TestApp();
        await using (var db = app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[migrations.FindIndex(name => name.EndsWith("_InsertStatutoryTaxRates", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        var standardId = Guid.CreateVersion7();
        var reducedId = Guid.CreateVersion7();
        await app.ExecuteAsync(
            $"""
            INSERT INTO tax_rates (id, tax_category, effective_from, percent) VALUES
                ('{standardId}', 'Standard', DATE '2019-10-01', 10),
                ('{reducedId}', 'Reduced', DATE '2019-10-01', 8);
            """);

        // 残りのマイグレーションを当て、見本データも入れる
        await app.PrepareDatabaseAsync();

        var ids = await app.QueryStringsAsync("SELECT id::text FROM tax_rates ORDER BY tax_category");
        Assert.Equal([reducedId.ToString(), standardId.ToString()], ids);
    }
}
