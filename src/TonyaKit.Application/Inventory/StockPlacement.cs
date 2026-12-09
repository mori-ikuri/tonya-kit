using TonyaKit.Domain;
using TonyaKit.Domain.Inventory;

namespace TonyaKit.Application.Inventory;

/// <summary>在庫を足す先。倉庫・棚と、その棚の在庫(初めて置く棚なら、この作業のまとまりで開いた在庫)。</summary>
internal sealed record StockPlace(Warehouse Warehouse, Location Location, StockLevel Level);

/// <summary>
/// 在庫を足す先の棚を選ぶ(調整で足すときと、返品で戻すとき)。
/// 既定の倉庫(コードのいちばん小さい倉庫)の中の、その商品の在庫がある棚(棚のコードのいちばん小さいもの)。
/// まだ在庫が無ければ、その倉庫のいちばん小さい棚に、在庫を開く(作業のまとまりに足す。保存は呼ぶ側)。
/// </summary>
internal static class StockPlacement
{
    public static async Task<Result<StockPlace>> FindOrOpenAsync(
        IUnitOfWork unitOfWork, Guid productId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var warehouse = await unitOfWork.Stock.FindDefaultWarehouseAsync(cancellationToken);
        if (warehouse is null)
        {
            return ApplicationErrors.WarehouseNotFound;
        }

        // 同じ商品の在庫は、なるべく同じ棚にまとめる(棚のコードの順に見て、在庫のある、いちばんはじめの棚)
        var locations = warehouse.Locations.OrderBy(location => location.Code, StringComparer.Ordinal).ToList();
        var levels = await unitOfWork.Stock.ListStockLevelsAsync(productId, warehouse.Id, cancellationToken);
        var level = locations
            .Select(location => levels.FirstOrDefault(candidate => candidate.LocationId == location.Id))
            .FirstOrDefault(candidate => candidate is not null);

        if (level is null)
        {
            if (locations.Count == 0)
            {
                return ApplicationErrors.LocationNotFound;
            }

            level = StockLevel.Open(Guid.CreateVersion7(now), productId, locations[0]);
            unitOfWork.Stock.Add(level);
        }

        return new StockPlace(warehouse, locations.Single(location => location.Id == level.LocationId), level);
    }
}
