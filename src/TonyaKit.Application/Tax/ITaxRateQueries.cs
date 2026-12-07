using TonyaKit.Domain.Tax;

namespace TonyaKit.Application.Tax;

/// <summary>税率の表を読み出す口。表はDBに持つ。</summary>
public interface ITaxRateQueries
{
    /// <summary>税率の表を、全部の行で返す(行は少ないので、まとめて読む)。</summary>
    Task<TaxRateTable> LoadTableAsync(CancellationToken cancellationToken = default);
}
