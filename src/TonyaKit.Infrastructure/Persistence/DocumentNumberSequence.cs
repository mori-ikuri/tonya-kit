using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Sales;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>伝票の連番を、DBのシーケンスから採る。</summary>
internal sealed class DocumentNumberSequence(IDbContextFactory<TonyaKitDbContext> contextFactory) : IDocumentNumberSequence
{
    public async Task<long> NextAsync(DocumentKind kind, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // シーケンスの名前は、コードの中の決まった値だけ(外からの入力は入らない)
        var query = kind switch
        {
            DocumentKind.SalesOrder =>
                db.Database.SqlQuery<long>($"SELECT nextval('sales_order_number_seq') AS \"Value\""),
            DocumentKind.Shipment =>
                db.Database.SqlQuery<long>($"SELECT nextval('shipment_number_seq') AS \"Value\""),
            DocumentKind.Sale =>
                db.Database.SqlQuery<long>($"SELECT nextval('sale_number_seq') AS \"Value\""),
            DocumentKind.CustomerPayment =>
                db.Database.SqlQuery<long>($"SELECT nextval('customer_payment_number_seq') AS \"Value\""),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "知らない伝票の種類です。"),
        };

        return await query.SingleAsync(cancellationToken);
    }
}
