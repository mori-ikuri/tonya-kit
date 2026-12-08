using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.MasterData;

/// <summary>会社の設定(会社名・住所・電話・登録番号・端数処理)と、登録番号の形。</summary>
public class CompanySettingsTests
{
    private static readonly CompanySettingsInput Sample = new(
        "株式会社みなも商会", "〒000-0000 架空県みなも市港町1-2-3", "000-0000-0000", "T0000000000001", RoundingMode.HalfUp);

    [Fact(DisplayName = "会社の設定は、会社名・住所・電話・登録番号・端数処理を持つ")]
    public void Create_keeps_all_items()
    {
        var settings = CompanySettings.Create(Guid.CreateVersion7(), Sample).Value;

        Assert.Equal("株式会社みなも商会", settings.CompanyName);
        Assert.Equal("〒000-0000 架空県みなも市港町1-2-3", settings.Address);
        Assert.Equal("000-0000-0000", settings.Phone);
        Assert.Equal("T0000000000001", settings.RegistrationNumber);
        Assert.Equal(RoundingMode.HalfUp, settings.RoundingMode);
    }

    [Fact(DisplayName = "端数処理を選ばなければ、切り捨て。住所・電話・登録番号は、無くてもよい")]
    public void Rounding_defaults_to_floor_and_other_items_are_optional()
    {
        var settings = CompanySettings.Create(Guid.CreateVersion7(), new("見本の会社")).Value;

        Assert.Equal(RoundingMode.Floor, settings.RoundingMode);
        Assert.Null(settings.Address);
        Assert.Null(settings.Phone);
        Assert.Null(settings.RegistrationNumber);
    }

    [Fact(DisplayName = "前後の空白は落とし、空の欄は「無し」にする")]
    public void Update_trims_and_turns_blank_into_null()
    {
        var settings = CompanySettings.Create(Guid.CreateVersion7(), Sample).Value;

        var updated = settings.Update(new(" 見本の会社 ", "  ", "", " T0000000000002 ", RoundingMode.Ceiling));

        Assert.True(updated.IsSuccess);
        Assert.Equal("見本の会社", settings.CompanyName);
        Assert.Null(settings.Address);
        Assert.Null(settings.Phone);
        Assert.Equal("T0000000000002", settings.RegistrationNumber);
        Assert.Equal(RoundingMode.Ceiling, settings.RoundingMode);
    }

    [Theory(DisplayName = "決まりに反する中身では、何も変えずに失敗を返す")]
    [InlineData("", null, null, null, RoundingMode.Floor, "master_data.name_required")]
    [InlineData("見本の会社", null, null, "T000000000001", RoundingMode.Floor, "company_settings.invalid_registration_number")]
    [InlineData("見本の会社", null, null, null, (RoundingMode)0, "company_settings.invalid_rounding_mode")]
    public void Invalid_update_changes_nothing(
        string companyName, string? address, string? phone, string? registrationNumber, RoundingMode rounding, string expectedCode)
    {
        var settings = CompanySettings.Create(Guid.CreateVersion7(), Sample).Value;

        var updated = settings.Update(new(companyName, address, phone, registrationNumber, rounding));

        Assert.Equal(expectedCode, updated.Error?.Code);
        Assert.Equal("株式会社みなも商会", settings.CompanyName);
        Assert.Equal("〒000-0000 架空県みなも市港町1-2-3", settings.Address);
        Assert.Equal("T0000000000001", settings.RegistrationNumber);
        Assert.Equal(RoundingMode.HalfUp, settings.RoundingMode);
    }

    [Fact(DisplayName = "会社名・住所・電話は、長さの上限を超えると失敗")]
    public void Too_long_items_are_rejected()
    {
        var settings = CompanySettings.Create(Guid.CreateVersion7(), Sample).Value;

        Assert.Equal(
            MasterDataErrors.CompanyNameTooLong,
            settings.Update(Sample with { CompanyName = new string('あ', CompanySettings.CompanyNameMaxLength + 1) }).Error);
        Assert.Equal(
            MasterDataErrors.AddressTooLong,
            settings.Update(Sample with { Address = new string('あ', CompanySettings.AddressMaxLength + 1) }).Error);
        Assert.Equal(
            MasterDataErrors.PhoneTooLong,
            settings.Update(Sample with { Phone = new string('0', CompanySettings.PhoneMaxLength + 1) }).Error);

        // 上限ちょうどは通る
        Assert.True(settings.Update(Sample with { CompanyName = new string('あ', CompanySettings.CompanyNameMaxLength) }).IsSuccess);
    }

    [Theory(DisplayName = "登録番号の形:T のあとに、半角の数字が13桁")]
    [InlineData("T0000000000001", true)]
    [InlineData("T1234567890123", true)]
    [InlineData("t0000000000001", false)]
    [InlineData("T000000000001", false)]
    [InlineData("T00000000000001", false)]
    [InlineData("0000000000001", false)]
    [InlineData("T0000-0000-00001", false)]
    [InlineData("T000000000000A", false)]
    [InlineData("T０００００００００００１", false)]
    [InlineData("T0000000000001\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Registration_number_shape(string? registrationNumber, bool expected)
    {
        Assert.Equal(expected, RegistrationNumberRule.IsValid(registrationNumber));
    }

    [Fact(DisplayName = "検査用の数字は確かめない(見本の番号は、わざと合わない形にしている)")]
    public void Check_digit_is_not_verified()
    {
        // T のあとの先頭の1桁(検査用の数字)が 0 で、法人番号としては合わない
        Assert.True(RegistrationNumberRule.IsValid("T0000000000001"));
        Assert.True(CompanySettings.Create(Guid.CreateVersion7(), Sample).IsSuccess);
    }
}
