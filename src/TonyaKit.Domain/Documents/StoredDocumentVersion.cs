using TonyaKit.Domain.Audit;

namespace TonyaKit.Domain.Documents;

/// <summary>
/// 保存した書類の、1つの版。版ごとに、探すための項目(取引の年月日・金額・取引先)と、ファイルの情報を持つ。
/// 差し替えると、新しい版が増える。前の版は、そのまま残る(書き換えない・消さない)。差し替えた版は、差し替えの理由も持つ。
/// </summary>
public sealed class StoredDocumentVersion
{
    public const int CounterpartyNameMaxLength = 200;

    public const int FileNameMaxLength = 255;

    public const int ContentTypeMaxLength = 100;

    /// <summary>SHA-256 の16進の長さ。</summary>
    public const int Sha256Length = 64;

    /// <summary>1つのファイルの大きさの上限(20MB)。</summary>
    public const int MaxContentLength = 20 * 1024 * 1024;

    /// <summary>金額の上限(12桁)。</summary>
    public const decimal MaxAmount = 999_999_999_999m;

    /// <summary>差し替えの理由の長さの上限(前後の空白を除いた長さ)。</summary>
    public const int ReplaceReasonMaxLength = 200;

    // 差し替えの理由で、改行とみなす文字(string.ReplaceLineEndings が改行とみなすもの:CR・LF・FF・NEL・LS・PS)
    private const string LineBreakCharacters = "\r\n\f\u0085\u2028\u2029";

    // ファイル名に使えない文字のうち、制御文字(Unicode の Cc。char.IsControl で見る)のほかのもの:
    // 行と段落の区切り(LS・PS)と、文字の向きを変える文字(Unicode の Bidi_Control:ALM・LRM・RLM・LRE・RLE・PDF・LRO・RLO・LRI・RLI・FSI・PDI)
    private const string InvalidFileNameCharacters =
        "\u2028\u2029\u061C\u200E\u200F\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069";

    // 保存の仕組みが読み出すときに使う
    private StoredDocumentVersion()
    {
        CounterpartyName = null!;
        FileName = null!;
        ContentType = null!;
        Sha256 = null!;
        StoredByName = null!;
    }

    private StoredDocumentVersion(
        Guid id, Guid storedDocumentId, int version, StoredDocumentVersionInput input, string? replaceReason)
    {
        Id = id;
        StoredDocumentId = storedDocumentId;
        Version = version;
        TransactionDate = input.TransactionDate;
        Amount = input.Amount;
        CounterpartyName = input.CounterpartyName.Trim();
        FileName = input.FileName.Trim();
        ContentType = input.ContentType.Trim();
        Sha256 = input.Sha256;
        Size = input.Size;
        StoredByUserId = input.StoredByUserId;
        StoredByName = input.StoredByName;
        StoredAt = input.StoredAt.ToUniversalTime();
        ReplaceReason = replaceReason;
    }

    public Guid Id { get; private set; }

    public Guid StoredDocumentId { get; private set; }

    /// <summary>版。1から始まり、差し替えるたびに1つ増える(画面の「読み出しの版」とは、別のもの)。</summary>
    public int Version { get; private set; }

    /// <summary>取引の年月日。</summary>
    public DateOnly TransactionDate { get; private set; }

    /// <summary>取引の金額(円の整数。返品などで、マイナスもある)。</summary>
    public decimal Amount { get; private set; }

    /// <summary>取引先の名前(書類に書いてある名前)。</summary>
    public string CounterpartyName { get; private set; }

    public string FileName { get; private set; }

    /// <summary>中身の型(例:application/pdf)。</summary>
    public string ContentType { get; private set; }

    /// <summary>ファイルの中身の SHA-256(16進の小文字64文字)。ファイルが変わっていないかを、これで確かめる。</summary>
    public string Sha256 { get; private set; }

    /// <summary>ファイルの大きさ(バイト)。</summary>
    public long Size { get; private set; }

    /// <summary>保存した人(利用者の Id)。</summary>
    public Guid StoredByUserId { get; private set; }

    /// <summary>保存した人(そのときの名前)。</summary>
    public string StoredByName { get; private set; }

    /// <summary>保存した時刻(UTC)。</summary>
    public DateTimeOffset StoredAt { get; private set; }

    /// <summary>
    /// 差し替えの理由(1行。前後の空白を除いたもの)。版1は差し替えではないので null、版2からは必ずある(DBの側でも守る)。
    /// </summary>
    public string? ReplaceReason { get; private set; }

    /// <summary>SHA-256 の16進(小文字64文字)か。</summary>
    public static bool IsSha256Hex(string? value) =>
        value is { Length: Sha256Length }
        && value.AsSpan().IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>
    /// ファイル名に、使えない文字があるか:制御文字(NUL・タブ・改行など。Unicode の Cc)・行と段落の区切り(LS・PS)・
    /// 文字の向きを変える文字(Unicode の Bidi_Control)。前後の空白を除いたあとの名前を渡す(前後のタブや改行は、空白として除く)。
    /// ファイル名は、使う人が選んだファイルの名前のまま入り、一覧・監査の記録・開くときの名前に出る。
    /// 向きを変える文字があると、拡張子が違って見える名前(例:「請求書」RLO「fdp.exe」が「請求書exe.pdf」と見える)を作れ、
    /// NUL は DB が受け取らない(保存のところで例外になる)ため、保存の前に断る。
    /// </summary>
    internal static bool HasInvalidFileNameCharacter(string fileName)
    {
        foreach (var character in fileName)
        {
            if (char.IsControl(character) || InvalidFileNameCharacters.Contains(character, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <param name="replaceReason">差し替えの理由。版1(初めての保存)は null を渡し、版2からは、使う人が書いた理由を渡す。</param>
    internal static Result<StoredDocumentVersion> Create(
        Guid id, Guid storedDocumentId, int version, StoredDocumentVersionInput input, string? replaceReason)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);

        // 版1は差し替えではないので、理由を持たない。渡すのは、プログラムのまちがい
        if (version == 1 && replaceReason is not null)
        {
            throw new ArgumentException("版1は差し替えではないので、差し替えの理由は渡せません。", nameof(replaceReason));
        }

        // ハッシュ値と保存した人は、使う人が入れるものではなく、プログラムが入れるもの。まちがいは例外にする
        if (!IsSha256Hex(input.Sha256))
        {
            throw new ArgumentException("ハッシュ値は、SHA-256 の16進(小文字64文字)で渡してください。", nameof(input));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(input.StoredByName);
        if (input.StoredByName.Length > AuditLog.ActorNameMaxLength)
        {
            throw new ArgumentException($"保存した人の名前は{AuditLog.ActorNameMaxLength}文字までです。", nameof(input));
        }

        var validated = Validate(input);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        if (version == 1)
        {
            return new StoredDocumentVersion(id, storedDocumentId, version, input, null);
        }

        var reason = NormalizeReplaceReason(replaceReason);
        if (reason.IsFailure)
        {
            return reason.Error;
        }

        return new StoredDocumentVersion(id, storedDocumentId, version, input, reason.Value);
    }

    /// <summary>
    /// 差し替えの理由の決まり:前後の空白を除いて、1文字以上・200文字以下で、改行を含まない(1行)。
    /// 通れば、前後の空白を除いた理由を返す(前後の改行も、空白として除く)。
    /// </summary>
    private static Result<string> NormalizeReplaceReason(string? replaceReason)
    {
        var reason = replaceReason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            return DocumentErrors.ReplaceReasonRequired;
        }

        if (reason.Length > ReplaceReasonMaxLength)
        {
            return DocumentErrors.ReplaceReasonTooLong;
        }

        if (reason.AsSpan().IndexOfAny(LineBreakCharacters) >= 0)
        {
            return DocumentErrors.ReplaceReasonHasLineBreak;
        }

        return reason;
    }

    private static Result Validate(StoredDocumentVersionInput input)
    {
        if (input.TransactionDate == default)
        {
            return DocumentErrors.TransactionDateRequired;
        }

        // 返品などで、マイナスの金額の書類もありうるので、0未満も通す
        if (input.Amount != decimal.Truncate(input.Amount) || Math.Abs(input.Amount) > MaxAmount)
        {
            return DocumentErrors.InvalidAmount;
        }

        if (string.IsNullOrWhiteSpace(input.CounterpartyName))
        {
            return DocumentErrors.CounterpartyRequired;
        }

        if (input.CounterpartyName.Trim().Length > CounterpartyNameMaxLength)
        {
            return DocumentErrors.CounterpartyTooLong;
        }

        if (string.IsNullOrWhiteSpace(input.FileName))
        {
            return DocumentErrors.FileNameRequired;
        }

        if (input.FileName.Trim().Length > FileNameMaxLength)
        {
            return DocumentErrors.FileNameTooLong;
        }

        if (HasInvalidFileNameCharacter(input.FileName.Trim()))
        {
            return DocumentErrors.FileNameHasInvalidCharacter;
        }

        if (string.IsNullOrWhiteSpace(input.ContentType))
        {
            return DocumentErrors.ContentTypeRequired;
        }

        if (input.ContentType.Trim().Length > ContentTypeMaxLength)
        {
            return DocumentErrors.ContentTypeTooLong;
        }

        if (input.Size <= 0)
        {
            return DocumentErrors.EmptyContent;
        }

        if (input.Size > MaxContentLength)
        {
            return DocumentErrors.ContentTooLarge;
        }

        return Result.Success();
    }
}

/// <summary>版に入れる中身(探すための項目・ファイルの情報・保存した人と時刻)。</summary>
public sealed record StoredDocumentVersionInput(
    DateOnly TransactionDate,
    decimal Amount,
    string CounterpartyName,
    string FileName,
    string ContentType,
    string Sha256,
    long Size,
    Guid StoredByUserId,
    string StoredByName,
    DateTimeOffset StoredAt);
