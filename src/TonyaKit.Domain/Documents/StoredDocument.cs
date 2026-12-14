namespace TonyaKit.Domain.Documents;

/// <summary>
/// 保存した書類(電子取引データとして残すファイル)。書類の種類と、版の並びを持つ。
/// 差し替えは、新しい版として足す。前の版も残し、版の履歴を読める。消す操作は作らない。
/// </summary>
public sealed class StoredDocument
{
    private readonly List<StoredDocumentVersion> _versions = [];

    // 保存の仕組みが読み出すときに使う
    private StoredDocument()
    {
    }

    private StoredDocument(Guid id, StoredDocumentType documentType)
    {
        Id = id;
        DocumentType = documentType;
    }

    public Guid Id { get; private set; }

    public StoredDocumentType DocumentType { get; private set; }

    /// <summary>版の並び(古い順)。</summary>
    public IReadOnlyList<StoredDocumentVersion> Versions => _versions.OrderBy(version => version.Version).ToList();

    /// <summary>いちばん新しい版。</summary>
    public StoredDocumentVersion Latest => _versions.MaxBy(version => version.Version)
        ?? throw new InvalidOperationException("版の無い書類はありません。");

    /// <summary>書類を初めて保存する(版1を作る)。</summary>
    public static Result<StoredDocument> Store(
        Guid id, StoredDocumentType documentType, Guid versionId, StoredDocumentVersionInput input)
    {
        if (!Enum.IsDefined(documentType))
        {
            return DocumentErrors.InvalidDocumentType;
        }

        var first = StoredDocumentVersion.Create(versionId, id, 1, input, null);
        if (first.IsFailure)
        {
            return first.Error;
        }

        var document = new StoredDocument(id, documentType);
        document._versions.Add(first.Value);
        return document;
    }

    /// <summary>
    /// 差し替える:いちばん新しい版の次の版を、差し替えの理由(1行)といっしょに足す。前の版は、そのまま残る。
    /// 自社の写し(請求書・納品書)は差し替えない(<see cref="StoredDocumentPolicy"/>)。
    /// </summary>
    /// <param name="reason">差し替えの理由。前後の空白を除いて、1文字以上・200文字以下で、改行を含まないもの。</param>
    public Result<StoredDocumentVersion> Replace(Guid versionId, StoredDocumentVersionInput input, string? reason)
    {
        // 自社の写しは、ユースケースが先に理由つきで断る。ここに来るのは、プログラムのまちがい
        if (!StoredDocumentPolicy.CanBeReplaced(DocumentType))
        {
            throw new InvalidOperationException("自社の写し(請求書・納品書)は、差し替えません。");
        }

        var next = StoredDocumentVersion.Create(versionId, Id, Latest.Version + 1, input, reason);
        if (next.IsFailure)
        {
            return next.Error;
        }

        _versions.Add(next.Value);
        return next.Value;
    }
}
