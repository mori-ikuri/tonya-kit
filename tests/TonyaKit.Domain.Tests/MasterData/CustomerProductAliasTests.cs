using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.MasterData;

/// <summary>
/// 呼び名の表(得意先の書き方 → 自社の商品。期1-4)。書き方は、そろえた形で持つ:
/// NFKC → 前後の空白を除く → 続く空白を1つに。200文字まで。空は不可。
/// </summary>
public class CustomerProductAliasTests
{
    private static readonly DateTimeOffset CreatedAt = new(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9));

    // 全角・半角の違う文字は、取り違えないように、\u の書き方で書く
    public static TheoryData<string, string, string> Normalized => new()
    {
        { "全角の数字は、半角に", "麦茶 \uFF12リットル", "麦茶 2リットル" },
        { "全角の英字と記号も、半角に", "\uFF21\uFF22\uFF23\uFF0D\uFF11\uFF08大\uFF09", "ABC-1(大)" },
        { "半角のカタカナは、全角に", "\uFF73\uFF70\uFF9B\uFF9D茶 2L", "\u30A6\u30FC\u30ED\u30F3茶 2L" },
        { "全角の空白は、半角の空白に", "缶ビール\u3000350", "缶ビール 350" },
        { "前後の空白(全角・タブ・改行を含む)は、除く", "\u3000 \t お茶 500ペット \n\u3000", "お茶 500ペット" },
        { "続く空白は、1つにする", "お茶    500  ペット", "お茶 500 ペット" },
        { "続く空白は、全角・タブ・改行が混ざっていても1つにする", "お茶 \t\u3000\r\n 500\u3000\u3000ペット", "お茶 500 ペット" },
        { "そろえた形は、もう一度そろえても変わらない", "お茶 500ペット", "お茶 500ペット" },
    };

    [Theory(DisplayName = "書き方は、NFKC・前後の空白を除く・続く空白を1つに、でそろえる")]
    [MemberData(nameof(Normalized))]
    public void Written_name_is_normalized(string because, string writtenName, string expected)
    {
        var normalized = CustomerProductAlias.NormalizeWrittenName(writtenName);

        Assert.True(normalized.IsSuccess, $"{because}:{normalized.Error?.Message}");
        Assert.Equal(expected, normalized.Value);
    }

    [Theory(DisplayName = "そろえたあとが空なら、書き方は入れられない")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" \t\r\n ")]
    public void Empty_written_name_is_rejected(string? writtenName)
    {
        Assert.Equal(MasterDataErrors.AliasWrittenNameRequired, CustomerProductAlias.NormalizeWrittenName(writtenName).Error);
    }

    [Fact(DisplayName = "書き方は200文字まで。長さは、そろえたあとで数える(前後と続く空白は数えない)")]
    public void Written_name_is_up_to_200_characters_after_normalization()
    {
        var longest = new string('茶', 200);

        Assert.Equal(longest, CustomerProductAlias.NormalizeWrittenName(longest).Value);
        Assert.Equal(longest, CustomerProductAlias.NormalizeWrittenName($"   {longest}   ").Value);
        Assert.Equal(
            MasterDataErrors.AliasWrittenNameTooLong,
            CustomerProductAlias.NormalizeWrittenName(longest + "茶").Error);

        // 全角の数字は半角の1文字に、続く空白(全角を含む)は1つにそろうので、そろえる前に202文字でも、200文字に収まる
        var spaced = new string('\uFF11', 198) + "\u3000\u3000 \uFF11";
        Assert.Equal(202, spaced.Length);
        Assert.Equal(new string('1', 198) + " 1", CustomerProductAlias.NormalizeWrittenName(spaced).Value);
    }

    [Fact(DisplayName = "そろえられない文字(対になっていないサロゲート)を含む書き方は、入れられない(例外にしない)")]
    public void Ill_formed_written_name_is_rejected()
    {
        Assert.Equal(
            MasterDataErrors.AliasWrittenNameInvalid,
            CustomerProductAlias.NormalizeWrittenName("お茶\ud800").Error);
    }

    [Fact(DisplayName = "呼び名は、そろえた書き方・得意先・商品と、作った時刻(UTC)を持つ。変えた時刻は、はじめは作った時刻")]
    public void Create_keeps_the_normalized_written_name()
    {
        var customerId = Guid.CreateVersion7();
        var productId = Guid.CreateVersion7();

        var alias = CustomerProductAlias.Create(Guid.CreateVersion7(), customerId, " 麦茶\u3000 \uFF12リットル ", productId, CreatedAt);

        Assert.True(alias.IsSuccess, alias.Error?.Message);
        Assert.Equal(customerId, alias.Value.CustomerId);
        Assert.Equal("麦茶 2リットル", alias.Value.WrittenName);
        Assert.Equal(productId, alias.Value.ProductId);
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero), alias.Value.CreatedAt);
        Assert.Equal(TimeSpan.Zero, alias.Value.CreatedAt.Offset);
        Assert.Equal(alias.Value.CreatedAt, alias.Value.UpdatedAt);
    }

    [Fact(DisplayName = "書き方が決まりに反すれば、呼び名は作れない")]
    public void Create_rejects_an_invalid_written_name()
    {
        var alias = CustomerProductAlias.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), " ", Guid.CreateVersion7(), CreatedAt);

        Assert.Equal(MasterDataErrors.AliasWrittenNameRequired, alias.Error);
    }

    [Fact(DisplayName = "商品を変えると、変えた時刻が進む。同じ商品なら、何も変わらない")]
    public void Changing_the_product_moves_the_updated_time()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var alias = CustomerProductAlias.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), "麦茶 2リットル", first, CreatedAt).Value;

        alias.ChangeProduct(first, CreatedAt.AddDays(1));
        Assert.Equal((first, alias.CreatedAt), (alias.ProductId, alias.UpdatedAt));

        alias.ChangeProduct(second, CreatedAt.AddDays(2));
        Assert.Equal((second, CreatedAt.AddDays(2).ToUniversalTime()), (alias.ProductId, alias.UpdatedAt));
        Assert.Equal(CreatedAt.ToUniversalTime(), alias.CreatedAt);
    }

    [Fact(DisplayName = "得意先か商品が空なのは、プログラムのまちがい(例外)")]
    public void Missing_customer_or_product_is_a_programming_error()
    {
        Assert.Throws<ArgumentException>(() => CustomerProductAlias.Create(
            Guid.CreateVersion7(), Guid.Empty, "お茶", Guid.CreateVersion7(), CreatedAt));
        Assert.Throws<ArgumentException>(() => CustomerProductAlias.Create(
            Guid.CreateVersion7(), Guid.CreateVersion7(), "お茶", Guid.Empty, CreatedAt));

        var alias = CustomerProductAlias.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), "お茶", Guid.CreateVersion7(), CreatedAt).Value;
        Assert.Throws<ArgumentException>(() => alias.ChangeProduct(Guid.Empty, CreatedAt));
    }
}
