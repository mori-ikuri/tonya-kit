using TonyaKit.Domain.Documents;

namespace TonyaKit.Domain.Tests.Documents;

/// <summary>保存した書類。差し替えは新しい版として足し、前の版は残す。差し替えた版は、差し替えの理由を持つ。消す操作は無い。</summary>
public class StoredDocumentTests
{
    private const string Reason = "取引先から、金額を直した書類が届いたため";

    private static readonly DateTimeOffset StoredAt = new(2027, 1, 4, 0, 30, 0, TimeSpan.Zero);

    private static readonly string Sha256OfSample = new('a', StoredDocumentVersion.Sha256Length);

    [Fact(DisplayName = "初めて保存すると、版1ができる(前後の空白は除く)")]
    public void Storing_creates_version_one()
    {
        var id = Guid.CreateVersion7();
        var versionId = Guid.CreateVersion7();

        var stored = StoredDocument.Store(
            id,
            StoredDocumentType.SupplierInvoice,
            versionId,
            Input() with { CounterpartyName = " 架空商店 ", FileName = " seikyusho.pdf ", ContentType = " application/pdf " });

        Assert.True(stored.IsSuccess, stored.Error?.Message);
        var document = stored.Value;
        Assert.Equal(id, document.Id);
        Assert.Equal(StoredDocumentType.SupplierInvoice, document.DocumentType);
        var version = Assert.Single(document.Versions);
        Assert.Same(version, document.Latest);
        Assert.Equal(versionId, version.Id);
        Assert.Equal(id, version.StoredDocumentId);
        Assert.Equal(1, version.Version);
        Assert.Equal(new DateOnly(2027, 1, 10), version.TransactionDate);
        Assert.Equal(10_000m, version.Amount);
        Assert.Equal("架空商店", version.CounterpartyName);
        Assert.Equal("seikyusho.pdf", version.FileName);
        Assert.Equal("application/pdf", version.ContentType);
        Assert.Equal(Sha256OfSample, version.Sha256);
        Assert.Equal(1234, version.Size);
        Assert.Equal("事務(見本)", version.StoredByName);
        Assert.Equal(StoredAt, version.StoredAt);

        // 版1は差し替えではないので、理由を持たない
        Assert.Null(version.ReplaceReason);
    }

    [Fact(DisplayName = "差し替えると、次の版が理由つきで増え、前の版はそのまま残る")]
    public void Replacing_adds_the_next_version_and_keeps_the_previous_ones()
    {
        var document = Store();
        var first = document.Latest;

        var second = document.Replace(Guid.CreateVersion7(), Input() with { Amount = 12_000m }, Reason);
        var third = document.Replace(Guid.CreateVersion7(), Input() with { Amount = 13_000m }, "もう一度、直した書類が届いたため");

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.True(third.IsSuccess, third.Error?.Message);
        Assert.Equal([1, 2, 3], document.Versions.Select(version => version.Version));
        Assert.Equal([10_000m, 12_000m, 13_000m], document.Versions.Select(version => version.Amount));
        Assert.Equal([null, Reason, "もう一度、直した書類が届いたため"], document.Versions.Select(version => version.ReplaceReason));
        Assert.Same(first, document.Versions[0]);
        Assert.Same(third.Value, document.Latest);
        Assert.All(document.Versions, version => Assert.Equal(document.Id, version.StoredDocumentId));
    }

    [Fact(DisplayName = "差し替えの理由は、前後の空白(と前後の改行)を除いて残す。除いたあとの200文字ちょうどは通る")]
    public void Reason_is_trimmed_and_200_characters_are_accepted()
    {
        var document = Store();
        var longest = new string('理', StoredDocumentVersion.ReplaceReasonMaxLength);

        var replaced = document.Replace(Guid.CreateVersion7(), Input(), $" \t{longest}\u3000\r\n");

        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        Assert.Equal(longest, replaced.Value.ReplaceReason);
    }

    public static TheoryData<string, string?, Error> InvalidReasons => new()
    {
        { "理由が無い", null, DocumentErrors.ReplaceReasonRequired },
        { "理由が空", "", DocumentErrors.ReplaceReasonRequired },
        { "空白だけ(全角の空白とタブを含む)", " \u3000\t ", DocumentErrors.ReplaceReasonRequired },
        { "改行だけ", "\r\n", DocumentErrors.ReplaceReasonRequired },
        { "201文字", new string('理', StoredDocumentVersion.ReplaceReasonMaxLength + 1), DocumentErrors.ReplaceReasonTooLong },
        { "前後の空白を除いても201文字", $" {new string('理', StoredDocumentVersion.ReplaceReasonMaxLength + 1)} ", DocumentErrors.ReplaceReasonTooLong },
        { "途中に改行(LF)", "1行目\n2行目", DocumentErrors.ReplaceReasonHasLineBreak },
        { "途中に改行(CR)", "1行目\r2行目", DocumentErrors.ReplaceReasonHasLineBreak },
        { "途中に改行(CRLF)", "1行目\r\n2行目", DocumentErrors.ReplaceReasonHasLineBreak },
        { "途中に行の区切り(U+2028)", "1行目\u20282行目", DocumentErrors.ReplaceReasonHasLineBreak },
        { "途中に段落の区切り(U+2029)", "1行目\u20292行目", DocumentErrors.ReplaceReasonHasLineBreak },
        { "途中に改ページ(FF)", "1行目\f2行目", DocumentErrors.ReplaceReasonHasLineBreak },
        { "途中に次の行(NEL。U+0085)", "1行目\u00852行目", DocumentErrors.ReplaceReasonHasLineBreak },
    };

    [Theory(DisplayName = "差し替えの理由が無い・空白だけ・201文字以上・改行を含むと、理由つきの失敗になり、版は増えない")]
    [MemberData(nameof(InvalidReasons))]
    public void Invalid_reason_is_rejected(string because, string? reason, Error expected)
    {
        var document = Store();

        var replaced = document.Replace(Guid.CreateVersion7(), Input(), reason);

        Assert.True(replaced.IsFailure, because);
        Assert.Equal(expected, replaced.Error);
        Assert.Single(document.Versions);
    }

    [Theory(DisplayName = "自社の写し(請求書・納品書)を差し替えようとするのは、プログラムのまちがい(例外)。版は増えない")]
    [InlineData(StoredDocumentType.Invoice)]
    [InlineData(StoredDocumentType.DeliveryNote)]
    public void Replacing_an_own_copy_is_a_programming_error(StoredDocumentType documentType)
    {
        var stored = StoredDocument.Store(Guid.CreateVersion7(), documentType, Guid.CreateVersion7(), Input());
        Assert.True(stored.IsSuccess, stored.Error?.Message);

        Assert.Throws<InvalidOperationException>(() => stored.Value.Replace(Guid.CreateVersion7(), Input(), Reason));
        Assert.Single(stored.Value.Versions);
    }

    [Fact(DisplayName = "差し替えの入力がまちがっていたら、版は増えない")]
    public void Invalid_replacement_adds_no_version()
    {
        var document = Store();

        var replaced = document.Replace(Guid.CreateVersion7(), Input() with { CounterpartyName = "" }, Reason);

        Assert.Equal(DocumentErrors.CounterpartyRequired, replaced.Error);
        Assert.Single(document.Versions);
    }

    [Fact(DisplayName = "書類の種類が無いものは、保存できない")]
    public void Unknown_document_type_is_rejected()
    {
        var stored = StoredDocument.Store(Guid.CreateVersion7(), (StoredDocumentType)99, Guid.CreateVersion7(), Input());

        Assert.Equal(DocumentErrors.InvalidDocumentType, stored.Error);
    }

    [Theory(DisplayName = "金額は円の整数で、12桁まで。返品などのマイナスもよい")]
    [InlineData("0", true)]
    [InlineData("-5400", true)]
    [InlineData("999999999999", true)]
    [InlineData("-999999999999", true)]
    [InlineData("1000000000000", false)]
    [InlineData("100.5", false)]
    [InlineData("0.01", false)]
    public void Amount_must_be_whole_yen_up_to_12_digits(string amount, bool accepted)
    {
        var stored = StoredDocument.Store(
            Guid.CreateVersion7(),
            StoredDocumentType.Invoice,
            Guid.CreateVersion7(),
            Input() with { Amount = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture) });

        Assert.Equal(accepted, stored.IsSuccess);
        if (!accepted)
        {
            Assert.Equal(DocumentErrors.InvalidAmount, stored.Error);
        }
    }

    public static TheoryData<string, StoredDocumentVersionInput, Error> InvalidInputs => new()
    {
        { "取引の年月日が無い", Input() with { TransactionDate = default }, DocumentErrors.TransactionDateRequired },
        { "取引先が空", Input() with { CounterpartyName = "  " }, DocumentErrors.CounterpartyRequired },
        { "取引先が長すぎる", Input() with { CounterpartyName = new string('商', 201) }, DocumentErrors.CounterpartyTooLong },
        { "ファイル名が空", Input() with { FileName = "" }, DocumentErrors.FileNameRequired },
        { "ファイル名が長すぎる", Input() with { FileName = new string('a', 256) }, DocumentErrors.FileNameTooLong },
        { "中身の型が空", Input() with { ContentType = " " }, DocumentErrors.ContentTypeRequired },
        { "中身の型が長すぎる", Input() with { ContentType = new string('a', 101) }, DocumentErrors.ContentTypeTooLong },
        { "中身が空", Input() with { Size = 0 }, DocumentErrors.EmptyContent },
        { "ファイルが大きすぎる", Input() with { Size = StoredDocumentVersion.MaxContentLength + 1L }, DocumentErrors.ContentTooLarge },
    };

    [Theory(DisplayName = "入力のまちがいは、理由つきの失敗になる")]
    [MemberData(nameof(InvalidInputs))]
    public void Invalid_input_is_rejected_with_a_reason(string reason, StoredDocumentVersionInput input, Error expected)
    {
        var stored = StoredDocument.Store(Guid.CreateVersion7(), StoredDocumentType.Invoice, Guid.CreateVersion7(), input);

        Assert.True(stored.IsFailure, reason);
        Assert.Equal(expected, stored.Error);
    }

    [Fact(DisplayName = "上限ちょうどの長さと大きさは、保存できる")]
    public void Limits_themselves_are_accepted()
    {
        var stored = StoredDocument.Store(
            Guid.CreateVersion7(),
            StoredDocumentType.Invoice,
            Guid.CreateVersion7(),
            Input() with
            {
                CounterpartyName = new string('商', StoredDocumentVersion.CounterpartyNameMaxLength),
                FileName = new string('a', StoredDocumentVersion.FileNameMaxLength),
                ContentType = new string('a', StoredDocumentVersion.ContentTypeMaxLength),
                Size = StoredDocumentVersion.MaxContentLength,
            });

        Assert.True(stored.IsSuccess, stored.Error?.Message);
    }

    [Theory(DisplayName = "ファイル名に、制御文字(NUL・タブ・改行など)・行と段落の区切り(LS・PS)・文字の向きを変える文字(ALM・LRM・RLM・LRE〜RLO・LRI〜PDI)があると、保存も差し替えもできず、版は増えない")]
    [InlineData(0x0000)]
    [InlineData(0x0009)]
    [InlineData(0x000A)]
    [InlineData(0x000D)]
    [InlineData(0x001F)]
    [InlineData(0x007F)]
    [InlineData(0x0085)]
    [InlineData(0x009F)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x061C)]
    [InlineData(0x200E)]
    [InlineData(0x200F)]
    [InlineData(0x202A)]
    [InlineData(0x202B)]
    [InlineData(0x202C)]
    [InlineData(0x202D)]
    [InlineData(0x202E)]
    [InlineData(0x2066)]
    [InlineData(0x2067)]
    [InlineData(0x2068)]
    [InlineData(0x2069)]
    public void File_name_with_an_invalid_character_is_rejected(int codePoint)
    {
        // 名前の途中に入れる(前後のタブや改行は、空白として除くので、断らない。下の確かめ)
        var input = Input() with { FileName = $"chumonsho{(char)codePoint}fdp.exe" };
        var document = Store();

        var stored = StoredDocument.Store(Guid.CreateVersion7(), StoredDocumentType.OrderDocument, Guid.CreateVersion7(), input);
        var replaced = document.Replace(Guid.CreateVersion7(), input, Reason);

        Assert.Equal(DocumentErrors.FileNameHasInvalidCharacter, stored.Error);
        Assert.Equal(DocumentErrors.FileNameHasInvalidCharacter, replaced.Error);
        Assert.Single(document.Versions);
    }

    [Fact(DisplayName = "ファイル名の前後のタブや改行は、空白として除いて残す。途中の全角の空白と、絵文字をつなぐ文字(ZWJ。向きは変えない)は使える")]
    public void File_name_with_ordinary_characters_is_accepted()
    {
        var tab = (char)0x0009;
        var lineBreak = $"{(char)0x000D}{(char)0x000A}";
        var ideographicSpace = (char)0x3000;

        // 家族の絵文字(男の人・女の人・女の子を、ZWJ でつないだもの)
        var family = string.Join((char)0x200D, char.ConvertFromUtf32(0x1F468), char.ConvertFromUtf32(0x1F469), char.ConvertFromUtf32(0x1F467));
        (string Given, string Kept)[] names =
        [
            ($"{tab}chumonsho.pdf{lineBreak}", "chumonsho.pdf"),
            ($"注文書{ideographicSpace}1月.pdf", $"注文書{ideographicSpace}1月.pdf"),
            ($"{family}の写真.png", $"{family}の写真.png"),
        ];

        foreach (var (given, kept) in names)
        {
            var document = Store();

            var replaced = document.Replace(Guid.CreateVersion7(), Input() with { FileName = given }, Reason);

            Assert.True(replaced.IsSuccess, replaced.Error?.Message);
            Assert.Equal(kept, replaced.Value.FileName);
        }
    }

    [Theory(DisplayName = "ハッシュ値が SHA-256 の16進(小文字64文字)でないのは、プログラムのまちがい(例外)")]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Malformed_hash_is_a_programming_error(string sha256)
    {
        Assert.Throws<ArgumentException>(() => StoredDocument.Store(
            Guid.CreateVersion7(), StoredDocumentType.Invoice, Guid.CreateVersion7(), Input() with { Sha256 = sha256 }));
    }

    [Fact(DisplayName = "保存した人の名前が無いのは、プログラムのまちがい(例外)")]
    public void Missing_stored_by_name_is_a_programming_error()
    {
        Assert.ThrowsAny<ArgumentException>(() => StoredDocument.Store(
            Guid.CreateVersion7(), StoredDocumentType.Invoice, Guid.CreateVersion7(), Input() with { StoredByName = " " }));
    }

    private static StoredDocument Store()
    {
        var stored = StoredDocument.Store(Guid.CreateVersion7(), StoredDocumentType.OrderDocument, Guid.CreateVersion7(), Input());
        Assert.True(stored.IsSuccess, stored.Error?.Message);
        return stored.Value;
    }

    private static StoredDocumentVersionInput Input() => new(
        TransactionDate: new DateOnly(2027, 1, 10),
        Amount: 10_000m,
        CounterpartyName: "架空商店",
        FileName: "chumonsho.pdf",
        ContentType: "application/pdf",
        Sha256: Sha256OfSample,
        Size: 1234,
        StoredByUserId: Guid.CreateVersion7(),
        StoredByName: "事務(見本)",
        StoredAt: StoredAt);
}
