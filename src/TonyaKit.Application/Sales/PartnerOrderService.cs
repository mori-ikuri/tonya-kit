using TonyaKit.Application.Auth;
using TonyaKit.Application.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>取引先の窓口のユースケース。</summary>
public sealed class PartnerOrderService(
    ISalesOrderQueries queries,
    IMasterDataQueries masterData,
    IPartnerDirectory partners)
{
    /// <summary>
    /// 取引先に見せる状態。確定(窓口では「受付」と出す)・一部出荷・出荷済み・取消。
    /// 下書きは、事務がまだ確かめていない中身なので、取引先には返さない。
    /// </summary>
    private static readonly SalesOrderStatus[] VisibleStatuses =
    [
        SalesOrderStatus.Confirmed,
        SalesOrderStatus.PartiallyShipped,
        SalesOrderStatus.Shipped,
        SalesOrderStatus.Cancelled,
    ];

    /// <summary>
    /// その利用者の会社(結びついている得意先)の注文のうち、下書きのほか(確定・一部出荷・出荷済み・取消)を返す。
    /// 「自分の会社の分だけ」と「下書きは見せない」の絞り込みは、画面ではなく、かならずここで行う。
    /// 画面からは利用者の Id だけを受け取り、どの得意先かは、ここでDBから引く。
    /// 得意先に結びついていない利用者には、null を返す(何も見せない)。
    /// </summary>
    public async Task<PartnerOrderList?> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var customerId = await partners.FindCustomerIdAsync(userId, cancellationToken);
        if (customerId is null)
        {
            return null;
        }

        var customerName = await masterData.FindCustomerNameAsync(customerId.Value, cancellationToken);
        if (customerName is null)
        {
            return null;
        }

        var orders = await queries.ListForCustomerAsync(customerId.Value, VisibleStatuses, cancellationToken);
        return new PartnerOrderList(customerName, orders);
    }
}
