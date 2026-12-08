using TonyaKit.Domain.Inventory;

namespace TonyaKit.Application.Inventory;

/// <summary>在庫の読み書き(作業のまとまりの中で使う)。</summary>
public interface IStockRepository
{
    /// <summary>商品のコードから、商品の Id を探す。無ければ null。</summary>
    Task<Guid?> FindProductIdAsync(string productCode, CancellationToken cancellationToken = default);

    /// <summary>既定の倉庫(コードのいちばん小さい倉庫)を、棚といっしょに読み出す。倉庫が無ければ null。</summary>
    Task<Warehouse?> FindDefaultWarehouseAsync(CancellationToken cancellationToken = default);

    /// <summary>ある倉庫の中の、商品の在庫(棚ごと)。</summary>
    Task<IReadOnlyList<StockLevel>> ListStockLevelsAsync(
        Guid productId, Guid warehouseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 引当に使う在庫:渡した商品の在庫を、倉庫のコードの順、棚のコードの順に返す
    /// (倉庫が1つなら、その倉庫の棚の順。この作業のまとまりで足して、まだ保存していない在庫も含める)。
    /// 引き当てるときは、この順に使い、引当を戻すときや出荷するときも、この順に見る。
    /// </summary>
    Task<IReadOnlyList<StockLevel>> ListAllocatableStockAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    void Add(StockLevel stockLevel);
}
