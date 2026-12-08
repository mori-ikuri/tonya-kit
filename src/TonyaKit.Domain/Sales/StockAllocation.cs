using TonyaKit.Domain.Inventory;

namespace TonyaKit.Domain.Sales;

/// <summary>
/// 引当(受注のために、在庫を取り置くこと)。受注の明細の引当と、在庫の引当を、いつも同じだけ動かす。
/// だから、商品ごとに「在庫の引当の数の合計 = 出荷を待っている受注の、明細の引当の数の合計」が保たれる。
/// 在庫は、渡された順(呼ぶ側が、既定の倉庫の棚のコードの順に並べる)に使う。
/// </summary>
public static class StockAllocation
{
    /// <summary>
    /// 受注の受注残を、使える在庫の範囲で引き当てる。足りない分は、受注残のまま残る。
    /// 明細の順に引き当て、明細ごとに、在庫を渡された順に使う。
    /// 返り値は、いま引き当てた数の合計(0 なら、何も引き当てなかった)。
    /// </summary>
    public static int AllocateBackorders(SalesOrder order, IReadOnlyList<StockLevel> stockLevels)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(stockLevels);

        if (!order.IsOpen)
        {
            throw new InvalidOperationException("引き当てられるのは、確定か一部出荷の受注だけです。");
        }

        var total = 0;
        foreach (var line in order.Lines.OrderBy(line => line.LineNumber))
        {
            foreach (var level in stockLevels.Where(level => level.ProductId == line.ProductId))
            {
                var quantity = Math.Min(line.BackorderQuantity, level.AvailableQuantity);
                if (quantity <= 0)
                {
                    continue;
                }

                level.Allocate(quantity);
                line.Allocate(quantity);
                total += quantity;
            }
        }

        return total;
    }

    /// <summary>
    /// 受注残を、古い受注から順に引き当て直す(在庫が増えたときや、取り消しで使える在庫が増えたとき)。
    /// 古い順は、受注日の順。同じ日なら、登録した順(Id は時刻順の UUID)。出荷を待っていない受注は、とばす。
    /// 返り値は、いま何か引き当てた受注(古い順)。
    /// </summary>
    public static IReadOnlyList<SalesOrder> Reallocate(IEnumerable<SalesOrder> orders, IReadOnlyList<StockLevel> stockLevels)
    {
        ArgumentNullException.ThrowIfNull(orders);
        ArgumentNullException.ThrowIfNull(stockLevels);

        var allocated = new List<SalesOrder>();
        foreach (var order in OldestFirst(orders.Where(order => order.HasBackorder)))
        {
            if (AllocateBackorders(order, stockLevels) > 0)
            {
                allocated.Add(order);
            }
        }

        return allocated;
    }

    /// <summary>引き当て直しの順(古い受注から):受注日の順、同じ日なら登録した順。</summary>
    public static IEnumerable<SalesOrder> OldestFirst(IEnumerable<SalesOrder> orders) =>
        orders.OrderBy(order => order.OrderDate).ThenBy(order => order.Id);

    /// <summary>
    /// 受注を取り消す(確定 → 取消)。引き当てていた在庫を、同じだけ戻す(使える在庫が増える)。
    /// 戻した在庫を、ほかの受注の受注残に引き当て直すのは、呼ぶ側が <see cref="Reallocate"/> で行う。
    /// </summary>
    public static Result Cancel(SalesOrder order, IReadOnlyList<StockLevel> stockLevels)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(stockLevels);

        var cancellable = order.CanCancel();
        if (cancellable.IsFailure)
        {
            return cancellable;
        }

        // 何かを変える前に、戻す先の在庫がそろっているかを確かめる(そろっていないのは、呼ぶ側のまちがい)
        foreach (var product in order.Lines.GroupBy(line => line.ProductId))
        {
            var allocated = product.Sum(line => line.AllocatedQuantity);
            var held = stockLevels.Where(level => level.ProductId == product.Key).Sum(level => level.AllocatedQuantity);
            if (held < allocated)
            {
                throw new InvalidOperationException("受注の引当を戻す先の在庫が、渡されていません。");
            }
        }

        var released = order.Cancel().Value;
        foreach (var (productId, quantity) in released)
        {
            var remaining = quantity;
            foreach (var level in stockLevels.Where(level => level.ProductId == productId && level.AllocatedQuantity > 0))
            {
                var release = Math.Min(remaining, level.AllocatedQuantity);
                level.Release(release);
                remaining -= release;
                if (remaining == 0)
                {
                    break;
                }
            }
        }

        return Result.Success();
    }
}
