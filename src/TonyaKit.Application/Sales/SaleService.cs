using TonyaKit.Application.Audit;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>
/// 売上のユースケース。売上は、出荷の確定で立つ(<see cref="ShipmentService"/>)。
/// ここでは、売上と納品書を見ることと、売上を直すこと(返品・赤黒)をする。
/// 売上は足すだけで、直すときは、元の売上を指す新しい売上を足す。
/// </summary>
public sealed class SaleService(
    IUnitOfWorkFactory unitOfWorkFactory,
    ISaleQueries queries,
    IMasterDataQueries masterData,
    IDocumentNumberSequence numbers,
    TimeProvider clock)
{
    private readonly BackorderReallocation _reallocation = new(numbers);

    /// <summary>売上の一覧(新しい順。返品・赤・黒も入る)。</summary>
    public Task<IReadOnlyList<SaleSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        queries.ListAllAsync(cancellationToken);

    /// <summary>売上の中身(明細・元の売上・この売上を指している売上つき)。無ければ null。</summary>
    public Task<SaleDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>出荷の納品書。まだ出荷を確定していなければ null。</summary>
    public Task<DeliveryNote?> FindDeliveryNoteAsync(Guid shipmentId, CancellationToken cancellationToken = default) =>
        queries.FindDeliveryNoteAsync(shipmentId, cancellationToken);

    /// <summary>
    /// 返品を立てる。元の売上を指すマイナスの売上を、今日(日本時間)の日付で立て、返した数だけ在庫を戻す(受け払い:返品)。
    /// 戻した在庫は、その商品の受注残に、古い受注から順に引き当て直す。
    /// 画面を開いたときの版(元の受注の版)から変わっていたら、何も変えずに「ぶつかった」を返す。
    /// 返品の売上・在庫・引き当て直し・監査の記録は、1回で保存する。
    /// </summary>
    public async Task<Result<SaleReturned>> ReturnAsync(
        SaleReturnRequest request, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();

        var opened = await OpenOriginalAsync(unitOfWork, request.OriginalSaleId, request.Version, cancellationToken);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        var (original, order, related) = opened.Value;
        var lines = await ToReturnLinesAsync(original, request.Lines, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        // 伝票の番号を採る前に、立てられるかを確かめる(通らない返品で、番号を進めない)
        var now = clock.GetUtcNow();
        var today = JapanCalendar.DateOf(now);
        var valid = Sale.ValidateReturn(original, related, lines.Value, today);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        var settings = await unitOfWork.CompanySettings.FindAsync(cancellationToken);
        var serial = await numbers.NextAsync(DocumentKind.Sale, cancellationToken);
        var number = DocumentNumber.Format(DocumentNumber.SalePrefix, today, serial);
        var created = Sale.CreateReturn(
            original,
            related,
            lines.Value,
            today,
            Guid.CreateVersion7(now),
            number,
            settings?.RoundingMode ?? RoundingMode.Floor);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var sale = created.Value;
        unitOfWork.Sales.Add(sale);

        // 返した数だけ、在庫を戻す(在庫を足すときと同じ棚。商品ごとに1つの受け払い)
        foreach (var product in sale.Lines.GroupBy(line => line.ProductId))
        {
            var placed = await StockPlacement.FindOrOpenAsync(unitOfWork, product.Key, now, cancellationToken);
            if (placed.IsFailure)
            {
                return placed.Error;
            }

            var recorded = placed.Value.Level.Record(
                Guid.CreateVersion7(now), StockMovementType.Return, -product.Sum(line => line.Quantity), now, $"返品 {number}");
            if (recorded.IsFailure)
            {
                return recorded.Error;
            }
        }

        // 戻した在庫を、その商品の受注残に、古い受注から順に引き当て直す
        var productIds = sale.Lines.Select(line => line.ProductId).Distinct().ToList();
        var stockLevels = await unitOfWork.Stock.ListAllocatableStockAsync(productIds, cancellationToken);
        var reallocated = await _reallocation.ReallocateAsync(unitOfWork, stockLevels, now, cancellationToken);

        // 同じ売上への返品と赤黒が、同時に通らないようにする
        unitOfWork.SalesOrders.Touch(order);

        unitOfWork.AuditLogs.Record(
            actor,
            now,
            new AuditTarget(AuditTargetType.Sale, sale.Id, sale.Number),
            AuditAction.Return,
            null,
            SaleSnapshot.Of(sale));

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new SaleReturned(sale.Id, sale.Number, reallocated);
    }

    /// <summary>
    /// 赤黒で直す。元の売上を、赤(全部をマイナスにした取り消しの伝票)と黒(単価を直した正しい伝票)の2つの売上で直す。
    /// 赤と黒の日付は、どちらも元の売上の日。伝票の番号は、どちらも今日(日本時間)の年月で採る。
    /// 画面を開いたときの版(元の受注の版)から変わっていたら、何も変えずに「ぶつかった」を返す。
    /// 赤・黒・監査の記録は、1回で保存する。
    /// </summary>
    public async Task<Result<SaleReversed>> ReverseAsync(
        SaleReversalRequest request, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();

        var opened = await OpenOriginalAsync(unitOfWork, request.OriginalSaleId, request.Version, cancellationToken);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        var (original, order, related) = opened.Value;
        if (request.Lines.Select(line => line.OriginalLineId).Distinct().Count() != request.Lines.Count)
        {
            return SalesErrors.LineNotInOriginalSale;
        }

        var unitPrices = request.Lines
            .Select(line => new SaleCorrectionLineInput(line.OriginalLineId, line.UnitPrice))
            .ToList();

        // 伝票の番号を採る前に、直せるかを確かめる(通らない赤黒で、番号を進めない)
        var valid = Sale.ValidateReversal(original, related, unitPrices);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        var now = clock.GetUtcNow();
        var today = JapanCalendar.DateOf(now);
        var settings = await unitOfWork.CompanySettings.FindAsync(cancellationToken);
        var reversalNumber = DocumentNumber.Format(
            DocumentNumber.SalePrefix, today, await numbers.NextAsync(DocumentKind.Sale, cancellationToken));
        var correctionNumber = DocumentNumber.Format(
            DocumentNumber.SalePrefix, today, await numbers.NextAsync(DocumentKind.Sale, cancellationToken));

        // 赤と黒は、同じ時刻に立てる。時刻順のUUID(版7)は、同じ時刻なら順がでたらめなので、小さい方を赤にする
        // (一覧や元の売上の画面は、主キーの順を立てた順として並べる。赤 → 黒の順にそろえる)
        var (reversalId, correctionId) = OrderedIds(now);
        var reversed = Sale.Reverse(
            original,
            related,
            unitPrices,
            (reversalId, reversalNumber),
            (correctionId, correctionNumber),
            settings?.RoundingMode ?? RoundingMode.Floor);
        if (reversed.IsFailure)
        {
            return reversed.Error;
        }

        var (reversal, correction) = reversed.Value;
        unitOfWork.Sales.Add(reversal);
        unitOfWork.Sales.Add(correction);

        // 同じ売上への返品と赤黒が、同時に通らないようにする
        unitOfWork.SalesOrders.Touch(order);

        unitOfWork.AuditLogs.Record(
            actor,
            now,
            new AuditTarget(AuditTargetType.Sale, original.Id, original.Number),
            AuditAction.Reverse,
            SaleSnapshot.Of(original),
            SaleReversalSnapshot.Of(reversed.Value));

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new SaleReversed(reversal.Id, reversal.Number, correction.Id, correction.Number);
    }

    /// <summary>
    /// 直す元の売上と、その受注と、元の売上を指している売上を読み出す。
    /// 画面を開いたときの版(元の受注の版)から変わっていたら、「ぶつかった」を返す。
    /// </summary>
    private static async Task<Result<(Sale Original, SalesOrder Order, IReadOnlyList<Sale> Related)>> OpenOriginalAsync(
        IUnitOfWork unitOfWork, Guid originalSaleId, RowVersion version, CancellationToken cancellationToken)
    {
        var original = await unitOfWork.Sales.FindAsync(originalSaleId, cancellationToken);
        if (original is null)
        {
            return ApplicationErrors.SaleNotFound;
        }

        // 売上は、かならず受注を指す(DBの外部キー)
        var order = await unitOfWork.SalesOrders.FindAsync(original.SalesOrderId, cancellationToken)
            ?? throw new InvalidOperationException("売上の受注がありません。");
        if (unitOfWork.SalesOrders.VersionOf(order) != version)
        {
            return ApplicationErrors.Conflict;
        }

        var related = await unitOfWork.Sales.ListByOriginalAsync(original.Id, cancellationToken);
        return (original, order, related);
    }

    /// <summary>同じ時刻の、時刻順のUUID(版7)を2つ、小さい順に返す(DBの uuid の順と、.NET の Guid の順は同じ)。</summary>
    private static (Guid First, Guid Second) OrderedIds(DateTimeOffset now)
    {
        var first = Guid.CreateVersion7(now);
        var second = Guid.CreateVersion7(now);
        return first.CompareTo(second) < 0 ? (first, second) : (second, first);
    }

    /// <summary>画面の返す明細を、返品の明細の入力にする。数量はバラの数に直す(ケースは入数を掛ける)。数が0の行は除く。</summary>
    private async Task<Result<IReadOnlyList<SaleReturnLineInput>>> ToReturnLinesAsync(
        Sale original, IReadOnlyList<SaleReturnRequestLine> requestLines, CancellationToken cancellationToken)
    {
        var productIds = original.Lines.Select(line => line.ProductId).Distinct().ToList();
        var terms = await masterData.GetProductTermsAsync(original.CustomerId, productIds, cancellationToken);

        var lines = new List<SaleReturnLineInput>();
        foreach (var requestLine in requestLines.Where(line => line.Quantity != 0))
        {
            var originalLine = original.Lines.SingleOrDefault(line => line.Id == requestLine.OriginalLineId);
            if (originalLine is null)
            {
                return SalesErrors.LineNotInOriginalSale;
            }

            if (!terms.TryGetValue(originalLine.ProductId, out var product))
            {
                return ApplicationErrors.ProductNotFound;
            }

            var pieces = QuantityConversion.ToPieces(requestLine.Quantity, requestLine.Unit, product.UnitsPerCase);
            if (pieces.IsFailure)
            {
                return pieces.Error;
            }

            lines.Add(new SaleReturnLineInput(originalLine.Id, pieces.Value));
        }

        if (lines.Count == 0)
        {
            return SalesErrors.NoReturnLines;
        }

        if (lines.Select(line => line.OriginalLineId).Distinct().Count() != lines.Count)
        {
            return SalesErrors.LineNotInOriginalSale;
        }

        return lines;
    }
}
