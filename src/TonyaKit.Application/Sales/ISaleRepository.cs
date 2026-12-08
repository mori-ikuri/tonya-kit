using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>売上を保存する口。売上は、出荷の確定で足すだけ(書き換える操作は無い)。</summary>
public interface ISaleRepository
{
    void Add(Sale sale);
}
