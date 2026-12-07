using System.Security.Cryptography;
using TonyaKit.Application.Audit;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Application.Documents;

/// <summary>
/// 書類の保存のユースケース(電子取引データの保存)。保存・差し替え・探す・版の履歴・開く。消す操作は無い。
/// 保存と差し替えは、監査の記録といっしょに行う。画面は期1-4で作る。
/// </summary>
public sealed class StoredDocumentService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IStoredDocumentQueries queries,
    IFileStore fileStore,
    TimeProvider clock)
{
    /// <summary>条件に合う書類を探す(取引の年月日・金額・取引先。組み合わせられる)。</summary>
    public Task<IReadOnlyList<StoredDocumentSummary>> SearchAsync(
        StoredDocumentSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        return queries.SearchAsync(search, cancellationToken);
    }

    /// <summary>書類と、版の履歴(古い順)。無ければ null。</summary>
    public Task<StoredDocumentDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>書類を初めて保存する(版1)。</summary>
    public async Task<Result<StoredDocumentSaved>> StoreAsync(
        StoredDocumentUpload upload, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentNullException.ThrowIfNull(actor);

        var now = clock.GetUtcNow();
        var sha256 = Sha256Of(upload.Content.Span);
        var stored = StoredDocument.Store(
            Guid.CreateVersion7(now),
            upload.DocumentType,
            Guid.CreateVersion7(now),
            new StoredDocumentVersionInput(
                upload.TransactionDate,
                upload.Amount,
                upload.CounterpartyName,
                upload.FileName,
                upload.ContentType,
                sha256,
                upload.Content.Length,
                actor.UserId,
                actor.Name,
                now));
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        var document = stored.Value;

        // ファイルを先に置いてから、DBに書く。DBの保存に失敗しても、置いたファイルは、どの版からも指されないだけで済む。
        // 逆の順だと、DBの版が、無いファイルを指すことがある
        await fileStore.SaveAsync(sha256, upload.Content, cancellationToken);

        await using var unitOfWork = unitOfWorkFactory.Begin();
        unitOfWork.StoredDocuments.Add(document);
        unitOfWork.AuditLogs.Record(
            actor,
            now,
            TargetOf(document),
            AuditAction.Store,
            null,
            StoredDocumentSnapshot.Of(document, document.Latest));

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new StoredDocumentSaved(document.Id, document.Latest.Version);
    }

    /// <summary>
    /// 書類を差し替える:新しい版を足す。前の版は、そのまま残る。
    /// 画面で見ていた版(replacement.ExpectedVersion)のあとに、ほかの人が差し替えていたら、何も足さずに「ぶつかった」を返す。
    /// </summary>
    public async Task<Result<StoredDocumentSaved>> ReplaceAsync(
        StoredDocumentReplacement replacement, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();
        var document = await unitOfWork.StoredDocuments.FindAsync(replacement.DocumentId, cancellationToken);
        if (document is null)
        {
            return ApplicationErrors.StoredDocumentNotFound;
        }

        if (document.Latest.Version != replacement.ExpectedVersion)
        {
            return ApplicationErrors.Conflict;
        }

        var before = StoredDocumentSnapshot.Of(document, document.Latest);
        var now = clock.GetUtcNow();
        var sha256 = Sha256Of(replacement.Content.Span);
        var replaced = document.Replace(
            Guid.CreateVersion7(now),
            new StoredDocumentVersionInput(
                replacement.TransactionDate,
                replacement.Amount,
                replacement.CounterpartyName,
                replacement.FileName,
                replacement.ContentType,
                sha256,
                replacement.Content.Length,
                actor.UserId,
                actor.Name,
                now));
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        await fileStore.SaveAsync(sha256, replacement.Content, cancellationToken);

        // 同じ時に、ほかの人も同じ版の次を足そうとしていたら、版の番号が重なるので、DBが断る(「ぶつかった」になる)
        unitOfWork.AuditLogs.Record(
            actor,
            now,
            TargetOf(document),
            AuditAction.Replace,
            before,
            StoredDocumentSnapshot.Of(document, replaced.Value));

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new StoredDocumentSaved(document.Id, replaced.Value.Version);
    }

    /// <summary>
    /// 書類の、ある版のファイルを開く。置き場所から読んだ中身のハッシュ値を、保存したときの値と比べ、
    /// 合わなければ(ファイルが書き換えられていたら)、中身を返さずに失敗を返す。
    /// </summary>
    public async Task<Result<StoredDocumentFile>> OpenAsync(
        Guid id, int version, CancellationToken cancellationToken = default)
    {
        var detail = await queries.FindAsync(id, cancellationToken);
        var found = detail?.Versions.SingleOrDefault(candidate => candidate.Version == version);
        if (found is null)
        {
            return ApplicationErrors.StoredDocumentNotFound;
        }

        var content = await fileStore.ReadAsync(found.Sha256, cancellationToken);
        if (content is null)
        {
            return ApplicationErrors.StoredFileMissing;
        }

        if (Sha256Of(content) != found.Sha256)
        {
            return ApplicationErrors.StoredFileChanged;
        }

        return new StoredDocumentFile(found.FileName, found.ContentType, content);
    }

    /// <summary>中身の SHA-256 を、16進の小文字で返す。</summary>
    private static string Sha256Of(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content));

    // 保存した書類には、伝票の番号が無い
    private static AuditTarget TargetOf(StoredDocument document) =>
        new(AuditTargetType.StoredDocument, document.Id, null);
}

/// <summary>監査の記録に残す、保存した書類の中身(1つの版)。</summary>
internal sealed record StoredDocumentSnapshot(
    StoredDocumentType DocumentType,
    int Version,
    DateOnly TransactionDate,
    decimal Amount,
    string CounterpartyName,
    string FileName,
    string ContentType,
    string Sha256,
    long Size)
{
    public static StoredDocumentSnapshot Of(StoredDocument document, StoredDocumentVersion version) => new(
        document.DocumentType,
        version.Version,
        version.TransactionDate,
        version.Amount,
        version.CounterpartyName,
        version.FileName,
        version.ContentType,
        version.Sha256,
        version.Size);
}
