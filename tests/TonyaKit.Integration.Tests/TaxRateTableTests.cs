using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Tax;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Integration.Tests;

/// <summary>税率の表は、DBに持つ(docs/phase-1.md 1-1 の手順3)。見本データで、標準10%・軽減8%を入れる。</summary>
public sealed class TaxRateTableTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public Task InitializeAsync() => _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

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
}
