namespace TonyaKit.Application.Sales;

/// <summary>出荷を、画面に出す形で読み出す口。</summary>
public interface IShipmentQueries
{
    /// <summary>出荷待ちの出荷を、古い順に返す。</summary>
    Task<IReadOnlyList<PendingShipment>> ListPendingAsync(CancellationToken cancellationToken = default);
}
