namespace TonyaKit.Domain.MasterData;

public static class MasterDataErrors
{
    public static readonly Error CodeRequired = new("master_data.code_required", "コードを入れてください。");
    public static readonly Error NameRequired = new("master_data.name_required", "名前を入れてください。");
    public static readonly Error InvalidUnitPrice = new("master_data.invalid_unit_price", "単価は0以上で、小数は2桁までです。");

    public static readonly Error InvalidUnitsPerCase =
        new("product.invalid_units_per_case", "入数(1ケースに入るバラの数)は、1以上にしてください。");

    public static readonly Error InvalidBillingMethod =
        new("customer.invalid_billing_method", "請求の形(締め請求・都度請求)を選んでください。");

    public static readonly Error ClosingDayRequired =
        new("customer.closing_day_required", "締め請求の得意先には、締日を入れてください。");

    public static readonly Error ClosingDayNotForPerSale =
        new("customer.closing_day_not_for_per_sale", "都度請求の得意先には、締日を入れません。");

    public static readonly Error InvalidDayOfMonth =
        new("customer.invalid_day_of_month", "日は、1〜28日か、末日にしてください。");

    public static readonly Error CollectionDueRequired =
        new("customer.collection_due_required", "回収の期日を入れてください。");

    public static readonly Error InvalidCollectionMonths =
        new("customer.invalid_collection_months", $"回収の期日の月は、当月から{CollectionDue.MaxMonthsAfter}か月あとまでにしてください。");

    public static readonly Error CollectionDueNotAfterClosing =
        new("customer.collection_due_not_after_closing", "締めの日の月のうちに回収するときは、回収の日を、締日より後にしてください。");

    public static readonly Error BillingAddressTooLong =
        new("customer.billing_address_too_long", $"請求先の住所は、{Customer.BillingAddressMaxLength}文字までです。");

    public static readonly Error ShipToNameRequired =
        new("ship_to.name_required", "納品先の名前を入れてください。");

    public static readonly Error ShipToNameTooLong =
        new("ship_to.name_too_long", $"納品先の名前は{ShipTo.NameMaxLength}文字までです。");

    public static readonly Error ShipToAddressRequired =
        new("ship_to.address_required", "納品先の住所を入れてください。");

    public static readonly Error ShipToAddressTooLong =
        new("ship_to.address_too_long", $"納品先の住所は{ShipTo.AddressMaxLength}文字までです。");

    public static readonly Error ShipToPhoneTooLong =
        new("ship_to.phone_too_long", $"納品先の電話は{ShipTo.PhoneMaxLength}文字までです。");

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

    public static readonly Error AliasWrittenNameRequired =
        new("customer_product_alias.written_name_required", "得意先の書き方(品名)を入れてください。");

    public static readonly Error AliasWrittenNameTooLong =
        new(
            "customer_product_alias.written_name_too_long",
            $"得意先の書き方(品名)は{CustomerProductAlias.WrittenNameMaxLength}文字までです。");

    public static readonly Error AliasWrittenNameInvalid =
        new("customer_product_alias.written_name_invalid", "得意先の書き方(品名)に、扱えない文字が入っています。");
}
