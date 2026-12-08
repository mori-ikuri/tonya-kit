namespace TonyaKit.Domain.MasterData;

/// <summary>
/// 会社の設定。会社名・住所・電話・登録番号・端数処理を持つ。1件だけ持つ。
/// ロゴ・締めの既定などは、使う期で足す。
/// </summary>
public sealed class CompanySettings
{
    public const int CompanyNameMaxLength = 200;

    public const int AddressMaxLength = 200;

    public const int PhoneMaxLength = 30;

    // 保存の仕組みが読み出すときに使う
    private CompanySettings()
    {
        CompanyName = null!;
    }

    private CompanySettings(Guid id)
    {
        Id = id;
        CompanyName = "";
        RoundingMode = RoundingMode.Floor;
    }

    public Guid Id { get; private set; }

    public string CompanyName { get; private set; }

    /// <summary>住所。郵便番号も含めて、1つの欄で持つ。無ければ null。</summary>
    public string? Address { get; private set; }

    /// <summary>電話。形は決めない。無ければ null。</summary>
    public string? Phone { get; private set; }

    /// <summary>
    /// 登録番号(適格請求書発行事業者の番号)。T のあとに数字が13桁。まだ無ければ null。
    /// 確かめるのは形だけ(<see cref="RegistrationNumberRule"/>)。
    /// </summary>
    public string? RegistrationNumber { get; private set; }

    /// <summary>端数処理。既定は切り捨て。</summary>
    public RoundingMode RoundingMode { get; private set; }

    public static Result<CompanySettings> Create(Guid id, CompanySettingsInput input)
    {
        var settings = new CompanySettings(id);
        var updated = settings.Update(input);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        return settings;
    }

    /// <summary>
    /// 中身を入れ替える。前後の空白は落とし、空の欄は「無し」(null)にする。
    /// 1つでも決まりに反していれば、何も変えずに失敗を返す。
    /// </summary>
    public Result Update(CompanySettingsInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var companyName = input.CompanyName?.Trim();
        if (string.IsNullOrEmpty(companyName))
        {
            return MasterDataErrors.NameRequired;
        }

        if (companyName.Length > CompanyNameMaxLength)
        {
            return MasterDataErrors.CompanyNameTooLong;
        }

        var address = EmptyToNull(input.Address);
        if (address?.Length > AddressMaxLength)
        {
            return MasterDataErrors.AddressTooLong;
        }

        var phone = EmptyToNull(input.Phone);
        if (phone?.Length > PhoneMaxLength)
        {
            return MasterDataErrors.PhoneTooLong;
        }

        var registrationNumber = EmptyToNull(input.RegistrationNumber);
        if (registrationNumber is not null && !RegistrationNumberRule.IsValid(registrationNumber))
        {
            return MasterDataErrors.InvalidRegistrationNumber;
        }

        if (!Enum.IsDefined(input.RoundingMode))
        {
            return MasterDataErrors.InvalidRoundingMode;
        }

        CompanyName = companyName;
        Address = address;
        Phone = phone;
        RegistrationNumber = registrationNumber;
        RoundingMode = input.RoundingMode;
        return Result.Success();
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>会社の設定に入れる中身。端数処理を選ばなければ、切り捨て。</summary>
public sealed record CompanySettingsInput(
    string CompanyName,
    string? Address = null,
    string? Phone = null,
    string? RegistrationNumber = null,
    RoundingMode RoundingMode = RoundingMode.Floor);
