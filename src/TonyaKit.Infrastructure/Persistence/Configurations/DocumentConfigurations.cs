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

    /// <summary>差し替えの理由は、版1には無く、版2からは必ずある(空の文字も断る)。この CHECK の名前。</summary>
    public const string ReplaceReasonCheckName = "ck_stored_document_versions_replace_reason";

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

        // 差し替えの理由(期1-4)。版1(初めての保存)には無く、版2から(差し替え)には必ずある。Domain で確かめ、DBの側でも守る
        // (足すだけの表なので、足すときに確かめれば、あとから崩れない)。前後の空白と改行の決まりは、Domain だけで確かめる。
        // 理由が空のときの「<> ''」は、真でも偽でもなく空になり、CHECK は空を通すので、空でないことも書く
        builder.Property(version => version.ReplaceReason).HasMaxLength(StoredDocumentVersion.ReplaceReasonMaxLength);
        builder.ToTable(table => table.HasCheckConstraint(
            ReplaceReasonCheckName,
            "(version = 1 AND replace_reason IS NULL)"
            + " OR (version > 1 AND replace_reason IS NOT NULL AND replace_reason <> '')"));

        builder.HasIndex(version => new { version.StoredDocumentId, version.Version })
            .IsUnique()
            .HasDatabaseName(VersionIndexName);

        // 探す口で使う:取引の年月日・金額
        builder.HasIndex(version => version.TransactionDate);
        builder.HasIndex(version => version.Amount);
    }
}
