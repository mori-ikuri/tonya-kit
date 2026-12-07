using TonyaKit.Domain.Documents;

namespace TonyaKit.Application.Documents;

/// <summary>保存した書類の読み書き(作業のまとまりの中で使う)。消す操作は無い。</summary>
public interface IStoredDocumentRepository
{
    /// <summary>書類を、すべての版といっしょに読み出す。無ければ null。</summary>
    Task<StoredDocument?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(StoredDocument document);
}
