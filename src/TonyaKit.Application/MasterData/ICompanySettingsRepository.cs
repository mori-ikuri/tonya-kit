using TonyaKit.Domain.MasterData;

namespace TonyaKit.Application.MasterData;

/// <summary>会社の設定を、読み出して保存する口。会社の設定は1件だけ持つ。</summary>
public interface ICompanySettingsRepository
{
    /// <summary>会社の設定を読み出す。まだ無ければ null。</summary>
    Task<CompanySettings?> FindAsync(CancellationToken cancellationToken = default);

    void Add(CompanySettings settings);

    /// <summary>読み出した会社の設定の版。保存が通ったあとに呼ぶと、保存したあとの新しい版を返す。</summary>
    RowVersion VersionOf(CompanySettings settings);
}
