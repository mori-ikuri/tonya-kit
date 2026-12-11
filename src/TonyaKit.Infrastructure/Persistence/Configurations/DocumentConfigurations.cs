using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

/// <summary>
/// 保存した書類。足すだけの表(行の書き換えと削除は、DBのトリガーが断る。マイグレーション AddStoredDocuments)。
/// 差し替えは、版の行を足すだけで、書類の行は書き換えない。書き換えないので、版(xmin)は持たない。
/// </summary>
internal sealed class StoredDocumentConfiguration : IEntityTypeConfiguration<StoredDocument>
{
    public void Configure(EntityTypeBuilder<StoredDocument> builder)
    {
        builder.HasKey(document => document.Id);
        builder.Property(document => document.Id).ValueGeneratedNever();
        builder.Property(document => document.DocumentType).HasConversion<string>().HasMaxLength(30);
        builder.Ignore(document => document.Latest);

        // 版は、書類といっしょに読み出す
        builder.HasMany(document => document.Versions)
            .WithOne()
            .HasForeignKey(version => version.StoredDocumentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(document => document.Versions).AutoInclude();
    }
}

/// <summary>保存した書類の版。足すだけの表。</summary>
internal sealed class StoredDocumentVersionConfiguration : IEntityTypeConfiguration<StoredDocumentVersion>
{
    /// <summary>
    /// 1つの書類の中で、版の番号は重ならない。同じ時に2人が同じ版の次を足そうとすると、あとの人の保存を、この索引が断る。
    /// </summary>
    public const string VersionIndexName = "ix_stored_document_versions_stored_document_id_version";

    public void Configure(EntityTypeBuilder<StoredDocumentVersion> builder)
    {
        builder.HasKey(version => version.Id);
        builder.Property(version => version.Id).ValueGeneratedNever();
        builder.Property(version => version.Amount).HasPrecision(12, 0);
        builder.Property(version => version.CounterpartyName).HasMaxLength(StoredDocumentVersion.CounterpartyNameMaxLength);
        builder.Property(version => version.FileName).HasMaxLength(StoredDocumentVersion.FileNameMaxLength);
        builder.Property(version => version.ContentType).HasMaxLength(StoredDocumentVersion.ContentTypeMaxLength);
        builder.Property(version => version.Sha256).HasMaxLength(StoredDocumentVersion.Sha256Length).IsFixedLength();
        builder.Property(version => version.StoredByName).HasMaxLength(AuditLog.ActorNameMaxLength);

        // 差し替えの理由(期1-4)。版1は空。版2からは必ずあるが、その決まりは Domain で確かめ、DBの CHECK にはしない
        // (期1-4より前に差し替えた版は、理由が無い。前からある開発のDBでも、マイグレーションが止まらないように)
        builder.Property(version => version.ReplaceReason).HasMaxLength(StoredDocumentVersion.ReplaceReasonMaxLength);

        builder.HasIndex(version => new { version.StoredDocumentId, version.Version })
            .IsUnique()
            .HasDatabaseName(VersionIndexName);

        // 探す口で使う:取引の年月日・金額
        builder.HasIndex(version => version.TransactionDate);
        builder.HasIndex(version => version.Amount);
    }
}
