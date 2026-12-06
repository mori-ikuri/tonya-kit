using TonyaKit.Application.Auth;
using TonyaKit.Application.MasterData;

namespace TonyaKit.Application.Sales;

/// <summary>取引先の窓口のユースケース。</summary>
public sealed class PartnerOrderService(
    ISalesOrderQueries queries,
    IMasterDataQueries masterData,
    IPartnerDirectory partners)
{
    /// <summary>
    /// その利用者の会社(結びついている得意先)の注文だけを返す。
    /// 「自分の会社の分だけ」の絞り込みは、画面ではなく、かならずここで行う。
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

        var orders = await queries.ListForCustomerAsync(customerId.Value, cancellationToken);
        return new PartnerOrderList(customerName, orders);
    }
}
