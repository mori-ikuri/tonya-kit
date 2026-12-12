using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Documents;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class StoredDocumentQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : IStoredDocumentQueries
{
    public async Task<IReadOnlyList<StoredDocumentSummary>> SearchAsync(
        StoredDocumentSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 比べるのは、それぞれの書類の、いちばん新しい版(それより新しい版が無いもの)
        var latest = db.StoredDocumentVersions.AsNoTracking()
            .Where(version => !db.StoredDocumentVersions.Any(
                later => later.StoredDocumentId == version.StoredDocumentId && later.Version > version.Version));

        // 入っている条件だけを、全部かける(範囲は、両端を含む)
        if (search.TransactionDateFrom is { } dateFrom)
        {
            latest = latest.Where(version => version.TransactionDate >= dateFrom);
        }

        if (search.TransactionDateTo is { } dateTo)
        {
            latest = latest.Where(version => version.TransactionDate <= dateTo);
        }

        if (search.AmountFrom is { } amountFrom)
        {
            latest = latest.Where(version => version.Amount >= amountFrom);
        }

        if (search.AmountTo is { } amountTo)
        {
            latest = latest.Where(version => version.Amount <= amountTo);
        }

        if (!string.IsNullOrWhiteSpace(search.Counterparty))
        {
            // 名前の一部で探す(% や _ も、ふつうの文字として探す)
            var counterparty = search.Counterparty.Trim();
            latest = latest.Where(version => version.CounterpartyName.Contains(counterparty));
        }

        var documents = db.StoredDocuments.AsNoTracking();
        if (search.DocumentType is { } documentType)
        {
            documents = documents.Where(document => document.DocumentType == documentType);
        }

        var rows = await (
                from version in latest
                join document in documents on version.StoredDocumentId equals document.Id
                orderby version.TransactionDate, document.Id
                select new { document.Id, document.DocumentType, Version = version })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => new StoredDocumentSummary(row.Id, row.DocumentType, StoredDocumentVersionDetail.Of(row.Version)))
            .ToList();
    }

    public async Task<StoredDocumentDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var document = await db.StoredDocuments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        return document is null
            ? null
            : new StoredDocumentDetail(
                document.Id,
                document.DocumentType,
                document.Versions.Select(StoredDocumentVersionDetail.Of).ToList());
    }
}
