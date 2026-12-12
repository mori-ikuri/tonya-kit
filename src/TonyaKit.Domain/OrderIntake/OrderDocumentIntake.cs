using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Domain.OrderIntake;

/// <summary>取り込みの状態。読み取り済み → 確定 の1回だけ動く。</summary>
public enum OrderDocumentIntakeStatus
{
    /// <summary>読み取り済み(下書きがあり、人の確定を待っている)。</summary>
    Read = 1,

    /// <summary>確定(人が下書きを直して確定し、受注を作った。原本は保存した書類になった)。</summary>
    Confirmed = 2,
}

/// <summary>
/// 注文書の取り込み(docs/03-business.md の6「注文書をAIで読む」)。
/// 事務が注文書のファイル(PDF か画像)を取り込むと、読み取り役が読み、その結果から下書きを作って持つ(読み取り済み)。
/// 事務が原本を見ながら下書きを直して確定すると、受注を作り、原本を保存した書類にし、直した所を持つ(確定)。
/// 読み取り役は確定しない(確定は、人だけがする)。ファイルの本体は、取り込んだときに、ファイルの置き場所に SHA-256 で置く。
/// </summary>
public sealed class OrderDocumentIntake
{
    /// <summary>読み取り役の名前の長さの上限。</summary>
    public const int ReaderNameMaxLength = 100;

    // 保存の仕組みが読み出すときに使う
    private OrderDocumentIntake()
    {
        FileName = null!;
        ContentType = null!;
        Sha256 = null!;
        ReaderName = null!;
        Reading = null!;
        Draft = null!;
        ReadByName = null!;
    }

    private OrderDocumentIntake(Guid id, OrderDocumentIntakeInput input)
    {
        Id = id;
        Status = OrderDocumentIntakeStatus.Read;
        FileName = input.FileName.Trim();
        ContentType = input.ContentType;
        Sha256 = input.Sha256;
        Size = input.Size;
        ReaderName = input.ReaderName;
        Reading = input.Reading;
        Draft = input.Draft;
        ReadByUserId = input.ReadByUserId;
        ReadByName = input.ReadByName;
        ReadAt = input.ReadAt.ToUniversalTime();
    }

    public Guid Id { get; private set; }

    public OrderDocumentIntakeStatus Status { get; private set; }

    /// <summary>取り込んだファイルの名前(前後の空白を除いたもの)。確定したときに、保存した書類のファイル名にもなる。</summary>
    public string FileName { get; private set; }

    /// <summary>中身の種類(PDF・PNG・JPEG。中身の頭のバイトで決めたもの)。</summary>
    public string ContentType { get; private set; }

    /// <summary>中身の SHA-256(16進の小文字64文字)。ファイルの置き場所のキーにもなる。</summary>
    public string Sha256 { get; private set; }

    /// <summary>ファイルの大きさ(バイト)。</summary>
    public long Size { get; private set; }

    /// <summary>読んだ読み取り役の名前(例:見本の読み取り役)。</summary>
    public string ReaderName { get; private set; }

    /// <summary>読み取りの結果(読み取り役が返したまま)。</summary>
    public OrderDocumentReading Reading { get; private set; }

    /// <summary>見せる下書き(読み取りの結果に、マスタと呼び名の表を当てたもの)。確定しても、取り込んだときのまま。</summary>
    public IntakeDraft Draft { get; private set; }

    /// <summary>取り込んだ人(利用者の Id)。</summary>
    public Guid ReadByUserId { get; private set; }

    /// <summary>取り込んだ人(そのときの名前)。</summary>
    public string ReadByName { get; private set; }

    /// <summary>取り込んだ時刻(UTC)。</summary>
    public DateTimeOffset ReadAt { get; private set; }

    /// <summary>確定した人(利用者の Id)。確定の前は null。</summary>
    public Guid? ConfirmedByUserId { get; private set; }

    /// <summary>確定した人(そのときの名前)。確定の前は null。</summary>
    public string? ConfirmedByName { get; private set; }

    /// <summary>確定した時刻(UTC)。確定の前は null。</summary>
    public DateTimeOffset? ConfirmedAt { get; private set; }

    /// <summary>確定で作った受注。確定の前は null。</summary>
    public Guid? SalesOrderId { get; private set; }

    /// <summary>確定で、原本を入れた保存した書類。確定の前は null。</summary>
    public Guid? StoredDocumentId { get; private set; }

    /// <summary>人が直した所(見せた下書きと、確定した中身の差)。確定の前は null。何も直さずに確定したら、空の並び。</summary>
    public IReadOnlyList<IntakeAmendment>? Amendments { get; private set; }

    /// <summary>
    /// 取り込むファイルの決まり:ファイル名がある(前後の空白を除いて、255文字まで。使えない文字を含まない。保存した書類の版と同じ決まり)・
    /// 中身が空でない・大きすぎない(20MBまで)。
    /// 読み取り役に渡す前に確かめられるように、取り込みを作らなくても呼べる。中身の種類は、呼ぶ側が中身の頭のバイトで確かめる。
    /// </summary>
    public static Result ValidateFile(string? fileName, long size)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return DocumentErrors.FileNameRequired;
        }

        if (fileName.Trim().Length > StoredDocumentVersion.FileNameMaxLength)
        {
            return DocumentErrors.FileNameTooLong;
        }

        // 制御文字(NUL・タブ・改行など)・行と段落の区切り・文字の向きを変える文字(StoredDocumentVersion.HasInvalidFileNameCharacter)。
        // ファイル名は、取り込みの一覧・監査の記録の対象の番号・確定でできる保存した書類に、そのまま入るので、ファイルを置く前に断る
        if (StoredDocumentVersion.HasInvalidFileNameCharacter(fileName.Trim()))
        {
            return DocumentErrors.FileNameHasInvalidCharacter;
        }

        if (size <= 0)
        {
            return DocumentErrors.EmptyContent;
        }

        if (size > StoredDocumentVersion.MaxContentLength)
        {
            return DocumentErrors.ContentTooLarge;
        }

        return Result.Success();
    }

    /// <summary>
    /// 読み取り済みの取り込みを作る。ファイルの決まり(<see cref="ValidateFile"/>)に反していれば、失敗を返す。
    /// 中身の種類・ハッシュ値・読み取り役の名前・読み取りの結果と下書き・取り込んだ人は、プログラムが入れるもの。まちがいは例外にする。
    /// </summary>
    public static Result<OrderDocumentIntake> Read(Guid id, OrderDocumentIntakeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Reading);
        ArgumentNullException.ThrowIfNull(input.Draft);

        if (input.ContentType is not (DocumentContentType.Pdf or DocumentContentType.Png or DocumentContentType.Jpeg))
        {
            throw new ArgumentException("中身の種類は、中身の頭のバイトで決めた PDF・PNG・JPEG のどれかを渡してください。", nameof(input));
        }

        if (!StoredDocumentVersion.IsSha256Hex(input.Sha256))
        {
            throw new ArgumentException("ハッシュ値は、SHA-256 の16進(小文字64文字)で渡してください。", nameof(input));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(input.ReaderName);
        if (input.ReaderName.Length > ReaderNameMaxLength)
        {
            throw new ArgumentException($"読み取り役の名前は{ReaderNameMaxLength}文字までです。", nameof(input));
        }

        EnsureActor(input.ReadByUserId, input.ReadByName);

        var validated = ValidateFile(input.FileName, input.Size);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        return new OrderDocumentIntake(id, input);
    }

    /// <summary>
    /// 確定にする:作った受注・原本を入れた保存した書類・直した所・確定した人と時刻を入れる。
    /// もう確定している取り込みは、断る(1つの取り込みからは、受注を1つだけ作る)。
    /// </summary>
    public Result Confirm(
        Guid salesOrderId,
        Guid storedDocumentId,
        IReadOnlyList<IntakeAmendment> amendments,
        Guid confirmedByUserId,
        string confirmedByName,
        DateTimeOffset confirmedAt)
    {
        ArgumentNullException.ThrowIfNull(amendments);
        if (salesOrderId == Guid.Empty)
        {
            throw new ArgumentException("作った受注を渡してください。", nameof(salesOrderId));
        }

        if (storedDocumentId == Guid.Empty)
        {
            throw new ArgumentException("原本を入れた保存した書類を渡してください。", nameof(storedDocumentId));
        }

        EnsureActor(confirmedByUserId, confirmedByName);

        if (Status != OrderDocumentIntakeStatus.Read)
        {
            return IntakeErrors.AlreadyConfirmed;
        }

        Status = OrderDocumentIntakeStatus.Confirmed;
        SalesOrderId = salesOrderId;
        StoredDocumentId = storedDocumentId;
        Amendments = amendments.ToList();
        ConfirmedByUserId = confirmedByUserId;
        ConfirmedByName = confirmedByName;
        ConfirmedAt = confirmedAt.ToUniversalTime();
        return Result.Success();
    }

    private static void EnsureActor(Guid userId, string userName)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("だれがしたか(利用者の Id)が要ります。", nameof(userId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        if (userName.Length > AuditLog.ActorNameMaxLength)
        {
            throw new ArgumentException($"利用者の名前は{AuditLog.ActorNameMaxLength}文字までです。", nameof(userName));
        }
    }
}

/// <summary>取り込みを作るときの中身(ファイルの情報・読み取り役と、その結果・下書き・取り込んだ人と時刻)。</summary>
public sealed record OrderDocumentIntakeInput(
    string FileName,
    string ContentType,
    string Sha256,
    long Size,
    string ReaderName,
    OrderDocumentReading Reading,
    IntakeDraft Draft,
    Guid ReadByUserId,
    string ReadByName,
    DateTimeOffset ReadAt);
