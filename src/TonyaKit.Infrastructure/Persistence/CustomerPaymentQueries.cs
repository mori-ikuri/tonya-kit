using System.Data;
using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Billing;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class CustomerPaymentQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : ICustomerPaymentQueries
{
    public async Task<IReadOnlyList<CustomerReceivable>> ListReceivablesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 得意先ごとの数は、どれも1つの文の中で出す(1つの文なので、同じ時点の中身になる)
        var totals = await ReceivableQueries
            .TotalsOf(db, db.Customers.AsNoTracking().OrderBy(customer => customer.Code))
            .ToListAsync(cancellationToken);
        return totals
            .Select(total => new CustomerReceivable(
                total.CustomerId, total.CustomerCode, total.CustomerName, total.OpenInvoiceAmount, total.CarryForwardBalance))
            .ToList();
    }

    public async Task<PaymentTarget?> FindTargetAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 得意先の数(最後の入金の連番・繰り越しの残り)と、残りのある請求書の、2つの文で読む。
        // 最後の連番と、請求書の残りが、同じ時点の中身になるように、作業のまとまりと同じ形で読む
        // (REPEATABLE READ のトランザクション。docs/05-architecture.md の5)。読むだけなので、コミットはしない(閉じると終わる)
        db.RequiresTransaction = true;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var totals = await ReceivableQueries
            .TotalsOf(db, db.Customers.AsNoTracking().Where(customer => customer.Id == customerId))
            .SingleOrDefaultAsync(cancellationToken);
        if (totals is null)
        {
            return null;
        }

        // 残りが0でない請求書(全額を消し込んだ請求書と、合計が0の請求書は出さない)。同じ文で読み、残りの符号で分ける:
        // 残りがプラスの請求書は、消し込める請求書。残りがマイナスの請求書(返品や赤の請求書)は、いまの決まりでは消し込めない
        // (消し込む額は1円以上)ので、当てる請求書には入れず、画面が知らせるために別に返す
        var invoices = await ReceivableQueries.IssuedInvoicesOf(db, customerId)
            .Where(invoice => invoice.TotalAmount - invoice.AppliedAmount != 0)
            .OrderBy(invoice => invoice.IssueDate)
            .ThenBy(invoice => invoice.Number)
            .ToListAsync(cancellationToken);
        var lines = invoices
            .Select(invoice => new OpenInvoice(
                invoice.InvoiceId, invoice.Number, invoice.IssueDate, invoice.DueDate, invoice.TotalAmount, invoice.AppliedAmount))
            .ToList();
        return new PaymentTarget(
            totals.CustomerId,
            totals.CustomerCode,
            totals.CustomerName,
            totals.LastSequence,
            totals.CarryForwardBalance,
            lines.Where(invoice => invoice.OpenAmount > 0).ToList(),
            lines.Where(invoice => invoice.OpenAmount < 0).ToList());
    }

    public async Task<IReadOnlyList<CustomerPaymentSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await (
                from payment in db.CustomerPayments.AsNoTracking()
                join customer in db.Customers.AsNoTracking() on payment.CustomerId equals customer.Id
                orderby payment.RecordedAt descending, payment.Id descending
                select new CustomerPaymentSummary(
                    payment.Id,
                    payment.Number,
                    payment.ReceivedOn,
                    payment.CustomerId,
                    customer.Name,
                    payment.ReceivedAmount,
                    payment.CarryForwardUsed,
                    payment.DifferenceKind,
                    payment.DifferenceAmount,
                    payment.RecordedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<CustomerPaymentDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 入金(消込の行つき)と、消込の行の請求書の番号・状態の、2つの文で読む。請求書の状態が、入金と同じ時点の中身になるように、
        // 作業のまとまりと同じ形で読む(REPEATABLE READ のトランザクション。docs/05-architecture.md の5)。読むだけなので、コミットはしない
        db.RequiresTransaction = true;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var found = await (
                from candidate in db.CustomerPayments.AsNoTracking()
                join customer in db.Customers.AsNoTracking() on candidate.CustomerId equals customer.Id
                where candidate.Id == id
                select new { Payment = candidate, CustomerCode = customer.Code, CustomerName = customer.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        var payment = found.Payment;
        var invoiceIds = payment.Applications.Select(application => application.InvoiceId).ToList();
        var invoices = await db.Invoices.AsNoTracking()
            .Where(invoice => invoiceIds.Contains(invoice.Id))
            .Select(invoice => new { invoice.Id, invoice.Number, invoice.IssueDate, invoice.Status })
            .ToDictionaryAsync(invoice => invoice.Id, cancellationToken);
        return new CustomerPaymentDetail(
            payment.Id,
            payment.Number,
            payment.CustomerId,
            found.CustomerCode,
            found.CustomerName,
            payment.ReceivedOn,
            payment.ReceivedAmount,
            payment.CarryForwardUsed,
            payment.DifferenceKind,
            payment.DifferenceAmount,
            payment.RecordedAt,
            payment.RecordedByName,
            payment.Applications
                .Select(application => (Application: application, Invoice: invoices[application.InvoiceId]))
                .OrderBy(line => line.Invoice.IssueDate)
                .ThenBy(line => line.Invoice.Number, StringComparer.Ordinal)
                .Select(line => new PaymentApplicationLine(
                    line.Invoice.Id, line.Invoice.Number, line.Invoice.IssueDate, line.Invoice.Status, line.Application.Amount))
                .ToList());
    }

    public async Task<InvoicePayments?> FindInvoicePaymentsAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 請求書(状態と請求の金額)と、当てた入金の、2つの文で読む。残りが、請求書と同じ時点の中身になるように、
        // 作業のまとまりと同じ形で読む(REPEATABLE READ のトランザクション。docs/05-architecture.md の5)。読むだけなので、コミットはしない
        db.RequiresTransaction = true;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var invoice = await db.Invoices.AsNoTracking()
            .Where(candidate => candidate.Id == invoiceId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.Number,
                candidate.Status,
                TotalAmount = candidate.TaxSummaries.Sum(summary => summary.TaxableAmount + summary.TaxAmount),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (invoice is null)
        {
            return null;
        }

        // 主キーは時刻順のUUID(版7)なので、主キーの順が、登録した順になる
        var payments = await (
                from payment in db.CustomerPayments.AsNoTracking()
                from application in payment.Applications
                where application.InvoiceId == invoiceId
                orderby payment.Id
                select new InvoicePaymentLine(payment.Id, payment.Number, payment.ReceivedOn, application.Amount))
            .ToListAsync(cancellationToken);
        return new InvoicePayments(invoice.Id, invoice.Number, invoice.Status, invoice.TotalAmount, payments);
    }
}
