using TonyaKit.Domain.Documents;

namespace TonyaKit.Domain.Tests.Documents;

/// <summary>保存した書類。差し替えは新しい版として足し、前の版は残す。消す操作は無い。</summary>
public class StoredDocumentTests
{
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
    }

    [Fact(DisplayName = "差し替えると、次の版が増え、前の版はそのまま残る")]
    public void Replacing_adds_the_next_version_and_keeps_the_previous_ones()
    {
        var document = Store();
        var first = document.Latest;

        var second = document.Replace(Guid.CreateVersion7(), Input() with { Amount = 12_000m });
        var third = document.Replace(Guid.CreateVersion7(), Input() with { Amount = 13_000m });

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.True(third.IsSuccess, third.Error?.Message);
        Assert.Equal([1, 2, 3], document.Versions.Select(version => version.Version));
        Assert.Equal([10_000m, 12_000m, 13_000m], document.Versions.Select(version => version.Amount));
        Assert.Same(first, document.Versions[0]);
        Assert.Same(third.Value, document.Latest);
        Assert.All(document.Versions, version => Assert.Equal(document.Id, version.StoredDocumentId));
    }

    [Theory(DisplayName = "自社の写し(請求書・納品書)を差し替えようとするのは、プログラムのまちがい(例外)。版は増えない")]
    [InlineData(StoredDocumentType.Invoice)]
    [InlineData(StoredDocumentType.DeliveryNote)]
    public void Replacing_an_own_copy_is_a_programming_error(StoredDocumentType documentType)
    {
        var stored = StoredDocument.Store(Guid.CreateVersion7(), documentType, Guid.CreateVersion7(), Input());
        Assert.True(stored.IsSuccess, stored.Error?.Message);

        Assert.Throws<InvalidOperationException>(() => stored.Value.Replace(Guid.CreateVersion7(), Input()));
        Assert.Single(stored.Value.Versions);
    }

    [Fact(DisplayName = "差し替えの入力がまちがっていたら、版は増えない")]
    public void Invalid_replacement_adds_no_version()
    {
        var document = Store();

        var replaced = document.Replace(Guid.CreateVersion7(), Input() with { CounterpartyName = "" });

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
