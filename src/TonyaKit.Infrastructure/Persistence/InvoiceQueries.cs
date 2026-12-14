using System.Data;
using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.Billing;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class InvoiceQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : IInvoiceQueries
{
    public async Task<IReadOnlyList<ClosingTarget>> ListClosingTargetsAsync(
        DateOnly today, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await ClosingTargetsOfAsync(db, today, cancellationToken);
    }

    public async Task<IReadOnlyList<UninvoicedSale>> ListPerSaleTargetsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var sales = await UninvoicedSalesOf(db, BillingMethod.PerSale).ToListAsync(cancellationToken);
        return InOrder(sales);
    }

    public async Task<IReadOnlyList<InvoiceSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var invoices = await db.Invoices.AsNoTracking()
            .OrderByDescending(invoice => invoice.IssuedAt)
            .Select(invoice => new
            {
                invoice.Id,
                invoice.Number,
                invoice.Status,
                invoice.BillingMethod,
                invoice.IssueDate,
                invoice.ClosingDate,
                invoice.CustomerName,
                TaxableAmount = invoice.TaxSummaries.Sum(summary => summary.TaxableAmount),
                TaxAmount = invoice.TaxSummaries.Sum(summary => summary.TaxAmount),
            })
            .ToListAsync(cancellationToken);

        return invoices
            .Select(invoice => new InvoiceSummary(
                invoice.Id,
                invoice.Number,
                invoice.Status,
                invoice.BillingMethod,
                invoice.IssueDate,
                invoice.ClosingDate,
                invoice.CustomerName,
                invoice.TaxableAmount + invoice.TaxAmount))
            .ToList();
    }

    public async Task<InvoiceDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 請求書は、行・税率ごとの合計・入れた売上の3つの集まりを持つ。1つの文で読むと、3つの数を掛けた数の行が返るので、
        // 集まりごとに文を分けて読む(AsSplitQuery)。
        // 分けて読んでも、出し直しの履歴まで、同じ時点の中身になるように、作業のまとまりと同じ形で読む
        // (REPEATABLE READ のトランザクション。docs/05-architecture.md の5)。読むだけなので、コミットはしない(閉じると終わる)。
        db.RequiresTransaction = true;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var found = await db.Invoices.AsNoTracking()
            .AsSplitQuery()
            .Where(invoice => invoice.Id == id)
            .Select(invoice => new
            {
                Invoice = invoice,
                Version = EF.Property<uint>(invoice, ConfigurationExtensions.VersionPropertyName),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        var invoice = found.Invoice;
        return new InvoiceDetail(
            invoice.Id,
            invoice.Number,
            invoice.Status,
            new RowVersion(found.Version),
            invoice.BillingMethod,
            invoice.IssueDate,
            invoice.PeriodStart,
            invoice.ClosingDate,
            invoice.DueDate,
            new InvoiceIssuer(invoice.IssuerName, invoice.IssuerAddress, invoice.IssuerPhone, invoice.RegistrationNumber),
            invoice.CustomerName,
            invoice.BillingAddress,
            invoice.IssuedAt,
            invoice.CancelledAt,
            invoice.ReplacesInvoiceNumber,
            invoice.CopyDocumentId,
            invoice.RoundingMode,
            invoice.Lines
                .Select(line => new InvoiceDetailLine(
                    line.LineNumber,
                    line.SaleId,
                    line.SaleNumber,
                    line.SaleKind,
                    line.SalesDate,
                    line.OriginalSaleNumber,
                    line.OriginalSalesDate,
                    line.ProductCode,
                    line.ProductName,
                    line.Quantity,
                    line.UnitPrice,
                    line.Amount,
                    line.TaxCategory,
                    line.TaxPercent))
                .ToList(),
            invoice.TaxSummaries
                .Select(summary => new InvoiceDetailTax(summary.TaxCategory, summary.TaxPercent, summary.TaxableAmount, summary.TaxAmount))
                .ToList(),
            await HistoryOfAsync(db, invoice, cancellationToken));
    }

    public async Task<IReadOnlyList<UninvoicedSale>> ListReissueSalesAsync(
        Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // はじめに請求書(得意先・請求の形・締めの日)を読んで、売上の選び方を決め、次の文で売上を読む。
        // 2つの文に分けて読むので、請求書の詳細(FindAsync)と同じく、作業のまとまりと同じ形で読む
        // (REPEATABLE READ のトランザクション。docs/05-architecture.md の5)。どちらの文も、はじめの文の時点の中身で読むので、
        // 読んでいる途中の、ほかの人の保存(売上・発行・取り消し)は混ざらない。読むだけなので、コミットはしない(閉じると終わる)。
        db.RequiresTransaction = true;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var invoice = await db.Invoices.AsNoTracking()
            .Where(candidate => candidate.Id == invoiceId)
            .Select(candidate => new { candidate.CustomerId, candidate.BillingMethod, candidate.ClosingDate })
            .SingleOrDefaultAsync(cancellationToken);
        if (invoice is null)
        {
            return [];
        }

        // 出し直し(InvoiceService.ReissueAsync)が入れる売上と、同じ選び方にする。
        // 締め請求:同じ締めの日までの、この請求書のほかの(取り消していない)請求書に入っていない売上。
        // 都度請求:この請求書に入れた売上
        var included = invoice is { BillingMethod: BillingMethod.Closing, ClosingDate: { } closingDate }
            ? db.Sales.AsNoTracking().Where(sale => sale.CustomerId == invoice.CustomerId
                && sale.SalesDate <= closingDate
                && !db.Invoices.Any(other => other.Id != invoiceId
                    && other.Sales.Any(link => link.SaleId == sale.Id && !link.IsCancelled)))
            : db.Sales.AsNoTracking().Where(sale => db.Invoices.Any(self => self.Id == invoiceId
                && self.Sales.Any(link => link.SaleId == sale.Id)));
        var sales = await (
                from sale in included
                join customer in db.Customers.AsNoTracking() on sale.CustomerId equals customer.Id
                select new UninvoicedSale(
                    sale.Id,
                    sale.Number,
                    sale.Kind,
                    sale.SalesDate,
                    sale.CustomerId,
                    customer.Name,
                    sale.Lines.Sum(line => line.Amount)))
            .ToListAsync(cancellationToken);
        return InOrder(sales);
    }

    /// <summary>
    /// 締め請求の得意先ごとの、締めの見込み(得意先のコードの順。<see cref="IInvoiceQueries.ListClosingTargetsAsync"/>)。
    /// 請求の画面と、ホームの締めの予定(<see cref="HomeQueries"/>)で、同じ読み方を使う。
    /// 得意先・まだ請求していない売上・発行済みの請求書の、3つの文で読む。ホームは、トランザクションを始めてから渡す。
    /// </summary>
    internal static async Task<IReadOnlyList<ClosingTarget>> ClosingTargetsOfAsync(
        TonyaKitDbContext db, DateOnly today, CancellationToken cancellationToken)
    {
        var customers = await db.Customers.AsNoTracking()
            .Where(customer => customer.BillingMethod == BillingMethod.Closing && customer.ClosingDay != null)
            .OrderBy(customer => customer.Code)
            .Select(customer => new { customer.Id, customer.Code, customer.Name, ClosingDay = customer.ClosingDay!.Value })
            .ToListAsync(cancellationToken);
        var customerIds = customers.Select(customer => customer.Id).ToList();

        var sales = await UninvoicedSalesOf(db, BillingMethod.Closing).ToListAsync(cancellationToken);
        var issued = await db.Invoices.AsNoTracking()
            .Where(invoice => customerIds.Contains(invoice.CustomerId)
                && invoice.BillingMethod == BillingMethod.Closing
                && invoice.Status == InvoiceStatus.Issued)
            .Select(invoice => new { invoice.CustomerId, ClosingDate = invoice.ClosingDate!.Value, invoice.Id, invoice.Number })
            .ToListAsync(cancellationToken);

        return customers
            .Select(customer =>
            {
                var period = ClosingPeriod.LatestUpTo(customer.ClosingDay, today);
                var issuedInvoice = issued.SingleOrDefault(invoice =>
                    invoice.CustomerId == customer.Id && invoice.ClosingDate == period.ClosingDate);
                return new ClosingTarget(
                    customer.Id,
                    customer.Code,
                    customer.Name,
                    customer.ClosingDay,
                    period.Start,
                    period.ClosingDate,
                    InOrder(sales.Where(sale => sale.CustomerId == customer.Id && sale.SalesDate <= period.ClosingDate)),
                    issuedInvoice is null ? null : new InvoiceReference(issuedInvoice.Id, issuedInvoice.Number));
            })
            .ToList();
    }

    /// <summary>
    /// 出し直しの履歴。締め請求は、同じ得意先・同じ締めの日の請求書。都度請求は、同じ売上を入れた請求書。発行した順。
    /// </summary>
    private static async Task<IReadOnlyList<InvoiceHistoryEntry>> HistoryOfAsync(
        TonyaKitDbContext db, Invoice invoice, CancellationToken cancellationToken)
    {
        var saleIds = invoice.Sales.Select(sale => sale.SaleId).ToList();
        var related = invoice.BillingMethod == BillingMethod.Closing
            ? db.Invoices.AsNoTracking().Where(candidate => candidate.CustomerId == invoice.CustomerId
                && candidate.BillingMethod == BillingMethod.Closing
                && candidate.ClosingDate == invoice.ClosingDate)
            : db.Invoices.AsNoTracking().Where(candidate => candidate.BillingMethod == BillingMethod.PerSale
                && candidate.Sales.Any(sale => saleIds.Contains(sale.SaleId)));

        var entries = await related
            .Select(candidate => new
            {
                candidate.Id,
                candidate.Number,
                candidate.Status,
                candidate.IssuedAt,
                candidate.CancelledAt,
                candidate.ReplacesInvoiceId,
                TaxableAmount = candidate.TaxSummaries.Sum(summary => summary.TaxableAmount),
                TaxAmount = candidate.TaxSummaries.Sum(summary => summary.TaxAmount),
            })
            .ToListAsync(cancellationToken);
        var numbers = entries.ToDictionary(entry => entry.Id, entry => entry.Number);

        return entries
            .OrderBy(entry => entry.IssuedAt)
            .ThenBy(entry => entry.Id)
            .Select(entry => new InvoiceHistoryEntry(
                entry.Id,
                entry.Number,
                entry.Status,
                entry.IssuedAt,
                entry.CancelledAt,
                entry.ReplacesInvoiceId is { } replaced ? numbers.GetValueOrDefault(replaced) : null,
                entry.TaxableAmount + entry.TaxAmount))
            .ToList();
    }

    /// <summary>
    /// その請求の形の得意先の、まだ請求していない売上(取り消していない請求書に入っていない売上)。得意先の名前つき。
    /// 絞り込みは、形を組み立てる前にする(組み立てたあとの形では、SQLに直せない)。
    /// </summary>
    private static IQueryable<UninvoicedSale> UninvoicedSalesOf(TonyaKitDbContext db, BillingMethod billingMethod) =>
        from sale in db.Sales.AsNoTracking()
        join customer in db.Customers.AsNoTracking() on sale.CustomerId equals customer.Id
        where customer.BillingMethod == billingMethod
            && !db.Invoices.Any(invoice => invoice.Sales.Any(link => link.SaleId == sale.Id && !link.IsCancelled))
        select new UninvoicedSale(
            sale.Id,
            sale.Number,
            sale.Kind,
            sale.SalesDate,
            sale.CustomerId,
            customer.Name,
            sale.Lines.Sum(line => line.Amount));

    /// <summary>売上の日・番号の順(請求書の行と同じ順)。</summary>
    private static List<UninvoicedSale> InOrder(IEnumerable<UninvoicedSale> sales) =>
        sales.OrderBy(sale => sale.SalesDate).ThenBy(sale => sale.Number, StringComparer.Ordinal).ToList();
}
