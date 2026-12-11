using System.Security.Cryptography;
using TonyaKit.Application.Audit;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Application.Documents;

/// <summary>
/// 書類を初めて保存する(版1)ときの、共通の手順。ファイルを置き、書類と監査の記録を、渡された作業のまとまりに足す(保存は呼ぶ側)。
/// 書類の保存(<see cref="StoredDocumentService"/>)と、請求書の写し(発行と同じ作業のまとまりで入れる)が使う。
/// </summary>
internal static class StoredDocumentWriter
{
    public static async Task<Result<StoredDocument>> AddAsync(
        IUnitOfWork unitOfWork,
        IFileStore fileStore,
        StoredDocumentUpload upload,
        Actor actor,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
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

        unitOfWork.StoredDocuments.Add(document);
        unitOfWork.AuditLogs.Record(
            actor,
            now,
            TargetOf(document),
            AuditAction.Store,
            null,
            StoredDocumentSnapshot.Of(document, document.Latest));
        return document;
    }

    /// <summary>中身の SHA-256 を、16進の小文字で返す。</summary>
    public static string Sha256Of(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content));

    // 保存した書類には、伝票の番号が無い
    public static AuditTarget TargetOf(StoredDocument document) =>
        new(AuditTargetType.StoredDocument, document.Id, null);
}
