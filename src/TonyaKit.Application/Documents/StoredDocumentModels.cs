using TonyaKit.Domain.Documents;

namespace TonyaKit.Application.Documents;

/// <summary>書類を初めて保存するときに渡すもの(ファイルと、探すための項目)。</summary>
public sealed record StoredDocumentUpload(
    StoredDocumentType DocumentType,
    DateOnly TransactionDate,
    decimal Amount,
    string CounterpartyName,
    string FileName,
    string ContentType,
    ReadOnlyMemory<byte> Content);

/// <summary>
/// 書類を差し替えるときに渡すもの。ExpectedVersion は、画面で見ていた版(そのときの、いちばん新しい版)。
/// その後に、ほかの人が差し替えていたら、何も足さずに「ぶつかった」を返す。
/// Reason は、差し替えの理由(1行。前後の空白を除いて、1文字以上・200文字以下)。版といっしょに残し、監査の記録にも残す。
/// 中身の種類は渡さない。差し替えでは、中身の頭のバイトで決める(<see cref="DocumentContentType"/>。呼ぶ側の言う種類は信じない)。
/// </summary>
public sealed record StoredDocumentReplacement(
    Guid DocumentId,
    int ExpectedVersion,
    DateOnly TransactionDate,
    decimal Amount,
    string CounterpartyName,
    string FileName,
    ReadOnlyMemory<byte> Content,
    string? Reason);

/// <summary>保存か差し替えのあとの、書類の Id と、できた版。</summary>
public sealed record StoredDocumentSaved(Guid Id, int Version);

/// <summary>
/// 書類を探す条件。どれも省ける。2つ以上を入れると、全部に合うものを探す。
/// 範囲は、両端を含む(始まりが終わりより後の範囲は、探さずに断る)。取引先は、名前の一部で探す。種類は、その種類だけを探す。
/// </summary>
public sealed record StoredDocumentSearch(
    DateOnly? TransactionDateFrom = null,
    DateOnly? TransactionDateTo = null,
    decimal? AmountFrom = null,
    decimal? AmountTo = null,
    string? Counterparty = null,
    StoredDocumentType? DocumentType = null);

/// <summary>探した結果の1行。いちばん新しい版の中身を持つ。</summary>
public sealed record StoredDocumentSummary(Guid Id, StoredDocumentType DocumentType, StoredDocumentVersionDetail Latest);

/// <summary>保存した書類と、版の履歴(古い順)。</summary>
public sealed record StoredDocumentDetail(
    Guid Id, StoredDocumentType DocumentType, IReadOnlyList<StoredDocumentVersionDetail> Versions)
{
    /// <summary>いちばん新しい版。</summary>
    public StoredDocumentVersionDetail Latest => Versions[^1];
}

/// <summary>1つの版の中身。ReplaceReason は、差し替えの理由(版1は null)。</summary>
public sealed record StoredDocumentVersionDetail(
    int Version,
    DateOnly TransactionDate,
    decimal Amount,
    string CounterpartyName,
    string FileName,
    string ContentType,
    string Sha256,
    long Size,
    Guid StoredByUserId,
    string StoredByName,
    DateTimeOffset StoredAt,
    string? ReplaceReason)
{
    public static StoredDocumentVersionDetail Of(StoredDocumentVersion version) => new(
        version.Version,
        version.TransactionDate,
        version.Amount,
        version.CounterpartyName,
        version.FileName,
        version.ContentType,
        version.Sha256,
        version.Size,
        version.StoredByUserId,
        version.StoredByName,
        version.StoredAt,
        version.ReplaceReason);
}

/// <summary>開いたファイル。中身は、保存したときのハッシュ値と合うことを確かめたもの。</summary>
public sealed record StoredDocumentFile(string FileName, string ContentType, byte[] Content);
