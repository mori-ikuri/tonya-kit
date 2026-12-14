using TonyaKit.Domain.MasterData;

namespace TonyaKit.Application.MasterData;

/// <summary>呼び名の表の読み書き(作業のまとまりの中で使う)。</summary>
public interface ICustomerProductAliasRepository
{
    /// <summary>その得意先の呼び名のうち、書き方(そろえた形)が合うもの。</summary>
    Task<IReadOnlyList<CustomerProductAlias>> ListAsync(
        Guid customerId, IReadOnlyCollection<string> writtenNames, CancellationToken cancellationToken = default);

    void Add(CustomerProductAlias alias);
}
