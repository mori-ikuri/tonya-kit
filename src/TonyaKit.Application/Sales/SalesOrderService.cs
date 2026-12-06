using TonyaKit.Application.MasterData;
using TonyaKit.Domain;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注のユースケース(事務のアプリが使う)。</summary>
public sealed class SalesOrderService(
    IUnitOfWorkFactory unitOfWorkFactory,
    ISalesOrderQueries queries,
    IMasterDataQueries masterData,
    IDocumentNumberSequence numbers,
    TimeProvider clock)
{
    /// <summary>受注の一覧(新しい順)。</summary>
    public Task<IReadOnlyList<SalesOrderSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        queries.ListAllAsync(cancellationToken);

    /// <summary>受注1件の中身。なければ null。</summary>
    public Task<SalesOrderDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>
    /// 下書きで保存する。新しい受注なら作り、すでにある下書きなら、得意先と明細を入れ替える。
    /// 成功したら、受注の Id を返す。
    /// </summary>
    public async Task<Result<Guid>> SaveDraftAsync(SalesOrderDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        if (draft.CustomerId == Guid.Empty)
        {
            return SalesErrors.CustomerRequired;
        }

        if (!await masterData.CustomerExistsAsync(draft.CustomerId, cancellationToken))
        {
            return ApplicationErrors.CustomerNotFound;
        }

        // 単価は、商品の標準の単価を使う(得意先ごとの単価は、期1で入れる)
        var productIds = draft.Lines.Select(line => line.ProductId).Where(id => id != Guid.Empty).Distinct().ToList();
        var unitPrices = await masterData.GetUnitPricesAsync(productIds, cancellationToken);
        var lines = new List<SalesOrderLineInput>(draft.Lines.Count);
        foreach (var line in draft.Lines)
        {
            if (line.ProductId == Guid.Empty)
            {
                return SalesErrors.ProductRequired;
            }

            if (!unitPrices.TryGetValue(line.ProductId, out var unitPrice))
            {
                return ApplicationErrors.ProductNotFound;
            }

            lines.Add(new SalesOrderLineInput(line.ProductId, line.Quantity, unitPrice));
        }

        // 番号を採る前に、明細を確かめる(入力のまちがいで、番号を無駄に進めないため)
        var validated = SalesOrder.ValidateLines(lines);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        await using var unitOfWork = unitOfWorkFactory.Begin();

        SalesOrder order;
        if (draft.Id is null)
        {
            var now = clock.GetUtcNow();
            var today = JapanCalendar.DateOf(now);
            var serial = await numbers.NextAsync(DocumentKind.SalesOrder, cancellationToken);
            var number = DocumentNumber.Format(DocumentNumber.SalesOrderPrefix, today, serial);

            var created = SalesOrder.CreateDraft(Guid.CreateVersion7(now), number, draft.CustomerId, today);
            if (created.IsFailure)
            {
                return created.Error;
            }

            order = created.Value;
            unitOfWork.SalesOrders.Add(order);
        }
        else
        {
            var found = await unitOfWork.SalesOrders.FindAsync(draft.Id.Value, cancellationToken);
            if (found is null)
            {
                return ApplicationErrors.SalesOrderNotFound;
            }

            order = found;
            var changed = order.ChangeCustomer(draft.CustomerId);
            if (changed.IsFailure)
            {
                return changed.Error;
            }
        }

        var replaced = order.ReplaceLines(lines);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return order.Id;
    }

    /// <summary>
    /// 確定する:下書き → 確定。あわせて、出荷待ちの出荷を作る。
    /// 期0では、受注1件を1回で全部出荷する。
    /// </summary>
    public async Task<Result> ConfirmAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = unitOfWorkFactory.Begin();

        var order = await unitOfWork.SalesOrders.FindAsync(id, cancellationToken);
        if (order is null)
        {
            return ApplicationErrors.SalesOrderNotFound;
        }

        var confirmed = order.Confirm();
        if (confirmed.IsFailure)
        {
            return confirmed;
        }

        var now = clock.GetUtcNow();
        var serial = await numbers.NextAsync(DocumentKind.Shipment, cancellationToken);
        var number = DocumentNumber.Format(DocumentNumber.ShipmentPrefix, JapanCalendar.DateOf(now), serial);

        var shipment = Shipment.CreateFor(order, Guid.CreateVersion7(now), number);
        if (shipment.IsFailure)
        {
            return shipment.Error;
        }

        unitOfWork.Shipments.Add(shipment.Value);
        return await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
