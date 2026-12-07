namespace TonyaKit.Domain.MasterData;

public static class MasterDataErrors
{
    public static readonly Error CodeRequired = new("master_data.code_required", "コードを入れてください。");
    public static readonly Error NameRequired = new("master_data.name_required", "名前を入れてください。");
    public static readonly Error InvalidUnitPrice = new("master_data.invalid_unit_price", "単価は0以上で、小数は2桁までです。");

    public static readonly Error CompanyNameTooLong =
        new("company_settings.name_too_long", $"会社名は{CompanySettings.CompanyNameMaxLength}文字までです。");

    public static readonly Error AddressTooLong =
        new("company_settings.address_too_long", $"住所は{CompanySettings.AddressMaxLength}文字までです。");

    public static readonly Error PhoneTooLong =
        new("company_settings.phone_too_long", $"電話は{CompanySettings.PhoneMaxLength}文字までです。");

    public static readonly Error InvalidRegistrationNumber =
        new("company_settings.invalid_registration_number", "登録番号は、T のあとに半角の数字を13桁で入れてください(例:T0000000000001)。");

    public static readonly Error InvalidRoundingMode =
        new("company_settings.invalid_rounding_mode", "端数処理を選んでください。");
}
