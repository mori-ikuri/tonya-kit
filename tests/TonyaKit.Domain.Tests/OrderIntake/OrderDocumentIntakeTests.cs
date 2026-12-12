using TonyaKit.Domain.Documents;
using TonyaKit.Domain.OrderIntake;

namespace TonyaKit.Domain.Tests.OrderIntake;

/// <summary>
/// 注文書の取り込み(期1-4)。読み取り済み → 確定 の1回だけ動く。
/// 取り込むファイルは、ファイル名があり(使えない文字を含まない)、空でなく、20MBまで。確定は1回だけ(受注は1つだけ作る)。
/// </summary>
public class OrderDocumentIntakeTests
{
    private static readonly DateTimeOffset ReadAt = new(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly Guid ClerkId = Guid.CreateVersion7();
    private static readonly string Sha256 = new('a', StoredDocumentVersion.Sha256Length);

    [Fact(DisplayName = "取り込むと、読み取り済みになり、ファイルの情報・読み取り役・読み取りの結果・下書き・取り込んだ人と時刻(UTC)を持つ")]
    public void Read_keeps_the_file_the_reading_and_the_draft()
    {
        var input = Input() with { FileName = "  chumon.pdf " };

        var intake = OrderDocumentIntake.Read(Guid.CreateVersion7(), input);

        Assert.True(intake.IsSuccess, intake.Error?.Message);
        var read = intake.Value;
        Assert.Equal(OrderDocumentIntakeStatus.Read, read.Status);
        Assert.Equal("chumon.pdf", read.FileName);
        Assert.Equal(DocumentContentType.Pdf, read.ContentType);
        Assert.Equal(Sha256, read.Sha256);
        Assert.Equal(1234, read.Size);
        Assert.Equal("見本の読み取り役", read.ReaderName);
        Assert.Same(input.Reading, read.Reading);
        Assert.Same(input.Draft, read.Draft);
        Assert.Equal((ClerkId, "事務(見本)"), (read.ReadByUserId, read.ReadByName));
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero), read.ReadAt);
        Assert.Equal(TimeSpan.Zero, read.ReadAt.Offset);
        Assert.Null(read.ConfirmedAt);
        Assert.Null(read.SalesOrderId);
        Assert.Null(read.StoredDocumentId);
        Assert.Null(read.Amendments);
    }

    [Fact(DisplayName = "ファイル名が無い・長すぎる・中身が空・大きすぎるファイルは、取り込めない")]
    public void File_rules_are_checked()
    {
        Assert.Equal(DocumentErrors.FileNameRequired, OrderDocumentIntake.ValidateFile(" ", 1).Error);
        Assert.Equal(DocumentErrors.FileNameRequired, OrderDocumentIntake.ValidateFile(null, 1).Error);
        Assert.Equal(
            DocumentErrors.FileNameTooLong,
            OrderDocumentIntake.ValidateFile(new string('a', StoredDocumentVersion.FileNameMaxLength + 1), 1).Error);
        Assert.Equal(DocumentErrors.EmptyContent, OrderDocumentIntake.ValidateFile("chumon.pdf", 0).Error);
        Assert.Equal(
            DocumentErrors.ContentTooLarge,
            OrderDocumentIntake.ValidateFile("chumon.pdf", StoredDocumentVersion.MaxContentLength + 1).Error);
        Assert.True(OrderDocumentIntake.ValidateFile(
            " " + new string('a', StoredDocumentVersion.FileNameMaxLength) + " ", StoredDocumentVersion.MaxContentLength).IsSuccess);

        // 取り込みを作るときも、同じ決まりで断る
        Assert.Equal(
            DocumentErrors.EmptyContent, OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { Size = 0 }).Error);
    }

    [Theory(DisplayName = "ファイル名に、制御文字(NUL・タブ・改行など)・行と段落の区切り(LS・PS)・文字の向きを変える文字(ALM・LRM・RLM・LRE〜RLO・LRI〜PDI)があると、取り込めない(保存した書類の版と同じ決まり)")]
    [InlineData(0x0000)]
    [InlineData(0x0009)]
    [InlineData(0x000A)]
    [InlineData(0x000D)]
    [InlineData(0x007F)]
    [InlineData(0x0085)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x061C)]
    [InlineData(0x200E)]
    [InlineData(0x200F)]
    [InlineData(0x202A)]
    [InlineData(0x202E)]
    [InlineData(0x2066)]
    [InlineData(0x2069)]
    public void File_name_with_an_invalid_character_is_rejected(int codePoint)
    {
        var fileName = $"chumon{(char)codePoint}fdp.exe";

        Assert.Equal(DocumentErrors.FileNameHasInvalidCharacter, OrderDocumentIntake.ValidateFile(fileName, 1).Error);
        Assert.Equal(
            DocumentErrors.FileNameHasInvalidCharacter,
            OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { FileName = fileName }).Error);
    }

    [Fact(DisplayName = "ファイル名の前後のタブや改行は、空白として除いて取り込む")]
    public void Tabs_and_line_breaks_around_the_file_name_are_trimmed()
    {
        var fileName = $"{(char)0x0009}chumon.pdf{(char)0x000D}{(char)0x000A}";

        var intake = OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { FileName = fileName });

        Assert.True(intake.IsSuccess, intake.Error?.Message);
        Assert.Equal("chumon.pdf", intake.Value.FileName);
    }

    [Fact(DisplayName = "中身の種類(PDF・PNG・JPEG のほか)・ハッシュ値・読み取り役・取り込んだ人のまちがいは、プログラムのまちがい(例外)")]
    public void Program_supplied_parts_are_guarded()
    {
        Assert.Throws<ArgumentException>(() => OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { ContentType = "text/html" }));
        Assert.Throws<ArgumentException>(() => OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { Sha256 = "ABC" }));
        Assert.ThrowsAny<ArgumentException>(() => OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { ReaderName = " " }));
        Assert.Throws<ArgumentException>(() => OrderDocumentIntake.Read(
            Guid.CreateVersion7(), Input() with { ReaderName = new string('a', OrderDocumentIntake.ReaderNameMaxLength + 1) }));
        Assert.Throws<ArgumentException>(() => OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { ReadByUserId = Guid.Empty }));
        Assert.ThrowsAny<ArgumentException>(() => OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { ReadByName = "" }));

        Assert.True(OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { ContentType = DocumentContentType.Png }).IsSuccess);
        Assert.True(OrderDocumentIntake.Read(Guid.CreateVersion7(), Input() with { ContentType = DocumentContentType.Jpeg }).IsSuccess);
    }

    [Fact(DisplayName = "確定すると、確定になり、作った受注・原本の書類・直した所・確定した人と時刻(UTC)を持つ")]
    public void Confirm_keeps_the_order_the_document_and_the_amendments()
    {
        var intake = OrderDocumentIntake.Read(Guid.CreateVersion7(), Input()).Value;
        var salesOrderId = Guid.CreateVersion7();
        var documentId = Guid.CreateVersion7();
        IntakeAmendment[] amendments = [new(IntakeAmendmentKind.Product, 2, "P0011 ほうじ茶 2L", "P0002 麦茶 2L")];

        var confirmed = intake.Confirm(salesOrderId, documentId, amendments, ClerkId, "事務(見本)", ReadAt.AddMinutes(5));

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Equal(OrderDocumentIntakeStatus.Confirmed, intake.Status);
        Assert.Equal((salesOrderId, documentId), (intake.SalesOrderId, intake.StoredDocumentId));
        Assert.Equal(amendments, intake.Amendments);
        Assert.Equal((ClerkId, "事務(見本)"), (intake.ConfirmedByUserId, intake.ConfirmedByName));
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 0, 5, 0, TimeSpan.Zero), intake.ConfirmedAt);
    }

    [Fact(DisplayName = "何も直さずに確定すると、直した所は空の並び(確定の前の null とは違う)")]
    public void Confirm_without_amendments_keeps_an_empty_list()
    {
        var intake = OrderDocumentIntake.Read(Guid.CreateVersion7(), Input()).Value;

        intake.Confirm(Guid.CreateVersion7(), Guid.CreateVersion7(), [], ClerkId, "事務(見本)", ReadAt);

        Assert.NotNull(intake.Amendments);
        Assert.Empty(intake.Amendments);
    }

    [Fact(DisplayName = "確定した取り込みは、もう一度は確定できない(中身は、はじめの確定のまま)")]
    public void Confirming_twice_is_rejected()
    {
        var intake = OrderDocumentIntake.Read(Guid.CreateVersion7(), Input()).Value;
        var first = Guid.CreateVersion7();
        intake.Confirm(first, Guid.CreateVersion7(), [], ClerkId, "事務(見本)", ReadAt);

        var second = intake.Confirm(Guid.CreateVersion7(), Guid.CreateVersion7(), [], ClerkId, "事務(見本)", ReadAt.AddMinutes(1));

        Assert.Equal(IntakeErrors.AlreadyConfirmed, second.Error);
        Assert.Equal(first, intake.SalesOrderId);
        Assert.Equal(ReadAt.ToUniversalTime(), intake.ConfirmedAt);
    }

    [Fact(DisplayName = "確定に、受注・書類・確定した人が欠けているのは、プログラムのまちがい(例外)")]
    public void Confirm_guards_program_supplied_parts()
    {
        var intake = OrderDocumentIntake.Read(Guid.CreateVersion7(), Input()).Value;

        Assert.Throws<ArgumentException>(() => intake.Confirm(Guid.Empty, Guid.CreateVersion7(), [], ClerkId, "事務(見本)", ReadAt));
        Assert.Throws<ArgumentException>(() => intake.Confirm(Guid.CreateVersion7(), Guid.Empty, [], ClerkId, "事務(見本)", ReadAt));
        Assert.Throws<ArgumentException>(() => intake.Confirm(Guid.CreateVersion7(), Guid.CreateVersion7(), [], Guid.Empty, "事務(見本)", ReadAt));
        Assert.ThrowsAny<ArgumentException>(() => intake.Confirm(Guid.CreateVersion7(), Guid.CreateVersion7(), [], ClerkId, " ", ReadAt));
        Assert.Equal(OrderDocumentIntakeStatus.Read, intake.Status);
    }

    private static OrderDocumentIntakeInput Input()
    {
        var reading = IntakeDraftTests.SampleReading();
        var draft = IntakeDraft.Build(reading, null, [], [], DateOnly.FromDateTime(ReadAt.Date));
        return new OrderDocumentIntakeInput(
            "chumon.pdf", DocumentContentType.Pdf, Sha256, 1234, "見本の読み取り役", reading, draft, ClerkId, "事務(見本)", ReadAt);
    }
}
