using TonyaKit.Application.Audit;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Application.Documents;

/// <summary>
/// 書類の保存のユースケース(電子取引データの保存)。保存・差し替え・探す・版の履歴・開く。消す操作は無い。
/// 保存と、見る・探す・開くは、役を見ない(事務のアプリに入れる役ならだれでも。アプリに入れるかは、ログインと画面が確かめる)。
/// 差し替えは、経理と管理者だけ(期1-4)。
/// 保存と差し替えは、監査の記録といっしょに行う。画面は期1-4で作る。
/// </summary>
public sealed class StoredDocumentService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IStoredDocumentQueries queries,
    IFileStore fileStore,
    TimeProvider clock)
{
    /// <summary>
    /// 条件に合う書類を探す(取引の年月日の範囲・金額の範囲・取引先・種類。組み合わせられる)。
    /// 範囲の始まりが終わりより後なら、探さずに失敗を返す(何も当たらないのではなく、入力のまちがいとして知らせる)。
    /// </summary>
    public async Task<Result<IReadOnlyList<StoredDocumentSummary>>> SearchAsync(
        StoredDocumentSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        if (search is { TransactionDateFrom: { } dateFrom, TransactionDateTo: { } dateTo } && dateFrom > dateTo)
        {
            return ApplicationErrors.StoredDocumentSearchDateRangeReversed;
        }

        if (search is { AmountFrom: { } amountFrom, AmountTo: { } amountTo } && amountFrom > amountTo)
        {
            return ApplicationErrors.StoredDocumentSearchAmountRangeReversed;
        }

        return Result<IReadOnlyList<StoredDocumentSummary>>.Success(await queries.SearchAsync(search, cancellationToken));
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
        await using var unitOfWork = unitOfWorkFactory.Begin();
        var added = await StoredDocumentWriter.AddAsync(unitOfWork, fileStore, upload, actor, now, cancellationToken);
        if (added.IsFailure)
        {
            return added.Error;
        }

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        var document = added.Value;
        return new StoredDocumentSaved(document.Id, document.Latest.Version);
    }

    /// <summary>
    /// 書類を差し替える:新しい版を足す。前の版は、そのまま残る。
    /// 差し替えは、経理と管理者だけができる。自社の写し(請求書・納品書)は、だれも差し替えない(<see cref="StoredDocumentPolicy"/>)。
    /// 画面で見ていた版(replacement.ExpectedVersion)のあとに、ほかの人が差し替えていたら、何も足さずに「ぶつかった」を返す。
    /// 新しい中身は、PDF と画像(PNG・JPEG)だけを受け取る。種類は、中身の頭のバイトで決め、その種類を版に残す(<see cref="DocumentContentType"/>)。
    /// </summary>
    public async Task<Result<StoredDocumentSaved>> ReplaceAsync(
        StoredDocumentReplacement replacement, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        ArgumentNullException.ThrowIfNull(actor);

        // 画面でも、経理と管理者のほかには差し替えの欄を出さないが、ユースケースでも確かめる。
        // 書類を読む前に確かめる(差し替えられない人には、書類があるかどうかも返さない)
        if (!StoredDocumentPolicy.MayReplace(actor.Roles))
        {
            return ApplicationErrors.StoredDocumentReplaceNotAllowed;
        }

        await using var unitOfWork = unitOfWorkFactory.Begin();
        var document = await unitOfWork.StoredDocuments.FindAsync(replacement.DocumentId, cancellationToken);
        if (document is null)
        {
            return ApplicationErrors.StoredDocumentNotFound;
        }

        // 自社の写しは、画面に差し替えの操作を出さないが、ここでも断る。読み込み直しても通らないので、版を比べる前に断る
        if (!StoredDocumentPolicy.CanBeReplaced(document.DocumentType))
        {
            return ApplicationErrors.StoredDocumentOwnCopyNotReplaceable;
        }

        if (document.Latest.Version != replacement.ExpectedVersion)
        {
            return ApplicationErrors.Conflict;
        }

        // 差し替えられるのは、受け取った書類(注文書・仕入先の請求書)だけなので、中身は PDF か画像(PNG・JPEG)に限る。
        // 種類は、中身の頭のバイトで決める(ファイル名や、送ってきた側の言う種類は信じない。
        // HTML などが版に入ると、開いたときに、事務のアプリの中でスクリプトが動きうるため)。空のファイルも、ここで断る
        var contentType = DocumentContentType.Detect(replacement.Content.Span);
        if (contentType is null)
        {
            return DocumentErrors.UnsupportedContentType;
        }

        var before = StoredDocumentSnapshot.Of(document, document.Latest);
        var now = clock.GetUtcNow();
        var sha256 = StoredDocumentWriter.Sha256Of(replacement.Content.Span);
        var replaced = document.Replace(
            Guid.CreateVersion7(now),
            new StoredDocumentVersionInput(
                replacement.TransactionDate,
                replacement.Amount,
                replacement.CounterpartyName,
                replacement.FileName,
                contentType,
                sha256,
                replacement.Content.Length,
                actor.UserId,
                actor.Name,
                now),
            replacement.Reason);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        await fileStore.SaveAsync(sha256, replacement.Content, cancellationToken);

        // 差し替えの理由は、後(新しい版)の中身に入る。
        // 同じ時に、ほかの人も同じ版の次を足そうとしていたら、版の番号が重なるので、DBが断る(「ぶつかった」になる)
        unitOfWork.AuditLogs.Record(
            actor,
            now,
            StoredDocumentWriter.TargetOf(document),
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

        if (StoredDocumentWriter.Sha256Of(content) != found.Sha256)
        {
            return ApplicationErrors.StoredFileChanged;
        }

        return new StoredDocumentFile(found.FileName, found.ContentType, content);
    }

}

/// <summary>監査の記録に残す、保存した書類の中身(1つの版)。ReplaceReason は、その版の差し替えの理由(版1は null)。</summary>
internal sealed record StoredDocumentSnapshot(
    StoredDocumentType DocumentType,
    int Version,
    DateOnly TransactionDate,
    decimal Amount,
    string CounterpartyName,
    string FileName,
    string ContentType,
    string Sha256,
    long Size,
    string? ReplaceReason)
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
        version.Size,
        version.ReplaceReason);
}
