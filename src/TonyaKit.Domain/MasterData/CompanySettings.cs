namespace TonyaKit.Domain.MasterData;

/// <summary>
/// 会社の設定。期0では、画面の上に出す会社名だけを持つ。
/// 登録番号・端数処理などは、使う期で足す。
/// </summary>
public sealed class CompanySettings
{
    // 保存の仕組みが読み出すときに使う
    private CompanySettings()
    {
        CompanyName = null!;
    }

    private CompanySettings(Guid id, string companyName)
    {
        Id = id;
        CompanyName = companyName;
    }

    public Guid Id { get; private set; }

    public string CompanyName { get; private set; }

    public static Result<CompanySettings> Create(Guid id, string companyName)
    {
        if (string.IsNullOrWhiteSpace(companyName))
        {
            return MasterDataErrors.NameRequired;
        }

        return new CompanySettings(id, companyName.Trim());
    }
}
