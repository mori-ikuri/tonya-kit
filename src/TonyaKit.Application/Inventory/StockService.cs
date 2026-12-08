using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Inventory;

namespace TonyaKit.Application.Inventory;

/// <summary>
/// 在庫のユースケース。在庫を調整で足す口だけ(開発の道具の add-stock と、テストが使う)。在庫の画面は期2。
/// 在庫が増えたら、その商品の受注残を、古い受注から順に引き当て直す(期1-2)。
/// </summary>
public sealed class StockService(IUnitOfWorkFactory unitOfWorkFactory, IDocumentNumberSequence numbers, TimeProvider clock)
{
    private readonly BackorderReallocation _reallocation = new(numbers);

    /// <summary>
    /// 在庫を、調整の受け払いとして足す。足す先は、既定の倉庫(コードのいちばん小さい倉庫)の中の、
    /// その商品の在庫がある棚(棚のコードのいちばん小さいもの)。まだ在庫が無ければ、その倉庫のいちばん小さい棚。
    /// 足したら、その商品の受注残を、古い受注から順に引き当て直し、出荷待ちの出荷を用意する。
    /// 在庫の数・受け払い・引き当て直しは、1回で保存する。
    /// </summary>
    public async Task<Result<StockAdded>> AddStockAsync(
        string productCode, int quantity, string? note = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(productCode);

        if (quantity < 1)
        {
            return InventoryErrors.QuantityToAddMustBePositive;
        }

        await using var unitOfWork = unitOfWorkFactory.Begin();

        var productId = await unitOfWork.Stock.FindProductIdAsync(productCode.Trim(), cancellationToken);
        if (productId is null)
        {
            return ApplicationErrors.ProductNotFound;
        }

        var warehouse = await unitOfWork.Stock.FindDefaultWarehouseAsync(cancellationToken);
        if (warehouse is null)
        {
            return ApplicationErrors.WarehouseNotFound;
        }

        // 同じ商品の在庫は、なるべく同じ棚にまとめる(棚のコードの順に見て、在庫のある、いちばんはじめの棚)
        var locations = warehouse.Locations.OrderBy(location => location.Code, StringComparer.Ordinal).ToList();
        var levels = await unitOfWork.Stock.ListStockLevelsAsync(productId.Value, warehouse.Id, cancellationToken);
        var level = locations
            .Select(location => levels.FirstOrDefault(candidate => candidate.LocationId == location.Id))
            .FirstOrDefault(candidate => candidate is not null);

        var now = clock.GetUtcNow();
        if (level is null)
        {
            if (locations.Count == 0)
            {
                return ApplicationErrors.LocationNotFound;
            }

            level = StockLevel.Open(Guid.CreateVersion7(now), productId.Value, locations[0]);
            unitOfWork.Stock.Add(level);
        }

        var recorded = level.Record(Guid.CreateVersion7(now), StockMovementType.Adjustment, quantity, now, note);
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        // 増えた在庫を、その商品の受注残に、古い受注から順に引き当て直す
        var stockLevels = await unitOfWork.Stock.ListAllocatableStockAsync([productId.Value], cancellationToken);
        var reallocated = await _reallocation.ReallocateAsync(unitOfWork, stockLevels, now, cancellationToken);

        // 在庫の数・受け払い・引き当て直しを、1回で保存する(全部通るか、何も変わらないか)
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        var locationCode = locations.Single(location => location.Id == level.LocationId).Code;
        return new StockAdded(
            productCode.Trim(), warehouse.Code, locationCode, level.Quantity, level.AvailableQuantity, reallocated);
    }
}
