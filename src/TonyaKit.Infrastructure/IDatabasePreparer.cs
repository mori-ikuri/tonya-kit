namespace TonyaKit.Infrastructure;

/// <summary>DBの準備(マイグレーションと見本データ)をする口。</summary>
public interface IDatabasePreparer
{
    /// <summary>
    /// DBの準備をする。DBがなければ作り、マイグレーションを当て、役を入れる。
    /// 開発の環境のときだけ、見本データも入れる。何度呼んでも、同じ結果になる。
    /// </summary>
    Task<DatabasePreparation> PrepareAsync(CancellationToken cancellationToken = default);
}

/// <summary>DBの準備で行ったこと。</summary>
/// <param name="AppliedMigrations">今回当てたマイグレーションの名前。すでに最新なら空。</param>
/// <param name="SampleDataSeeded">見本データを入れたか(開発の環境のときだけ true)。</param>
public sealed record DatabasePreparation(IReadOnlyList<string> AppliedMigrations, bool SampleDataSeeded);
