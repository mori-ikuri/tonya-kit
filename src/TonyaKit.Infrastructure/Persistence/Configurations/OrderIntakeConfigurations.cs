using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

/// <summary>
/// 注文書の取り込み(期1-4)。読み取りの結果・下書き・直した所は、Domain の形のまま JSON にして jsonb の列に持つ。
/// 読み取り済み → 確定 の1回だけ書き換えるので、版(xmin)で、2人が同じ取り込みを確定したときのぶつかりを見つける。
/// </summary>
internal sealed class OrderDocumentIntakeConfiguration : IEntityTypeConfiguration<OrderDocumentIntake>
{
    /// <summary>
    /// 状態と、確定の中身がそろっていること(読み取り済みには、確定の中身が無い。確定には、全部ある)。この CHECK の名前。
    /// </summary>
    public const string StatusCheckName = "ck_order_document_intakes_status";

    public void Configure(EntityTypeBuilder<OrderDocumentIntake> builder)
    {
        builder.HasKey(intake => intake.Id);
        builder.Property(intake => intake.Id).ValueGeneratedNever();
        builder.Property(intake => intake.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(intake => intake.FileName).HasMaxLength(StoredDocumentVersion.FileNameMaxLength);
        builder.Property(intake => intake.ContentType).HasMaxLength(StoredDocumentVersion.ContentTypeMaxLength);
        builder.Property(intake => intake.Sha256).HasMaxLength(StoredDocumentVersion.Sha256Length).IsFixedLength();
        builder.Property(intake => intake.ReaderName).HasMaxLength(OrderDocumentIntake.ReaderNameMaxLength);
        builder.Property(intake => intake.Reading)
            .HasConversion(JsonColumn.Converter<OrderDocumentReading>(), JsonColumn.Comparer<OrderDocumentReading>())
            .HasColumnType("jsonb");
        builder.Property(intake => intake.Draft)
            .HasConversion(JsonColumn.Converter<IntakeDraft>(), JsonColumn.Comparer<IntakeDraft>())
            .HasColumnType("jsonb");
        builder.Property(intake => intake.Amendments)
            .HasConversion(
                JsonColumn.Converter<IReadOnlyList<IntakeAmendment>?>(), JsonColumn.Comparer<IReadOnlyList<IntakeAmendment>?>())
            .HasColumnType("jsonb");
        builder.Property(intake => intake.ReadByName).HasMaxLength(AuditLog.ActorNameMaxLength);
        builder.Property(intake => intake.ConfirmedByName).HasMaxLength(AuditLog.ActorNameMaxLength);

        // 確定で作った受注と、原本を入れた保存した書類(どちらも消さないので、消すときの動きは、断る)
        builder.HasOne<SalesOrder>()
            .WithMany()
            .HasForeignKey(intake => intake.SalesOrderId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StoredDocument>()
            .WithMany()
            .HasForeignKey(intake => intake.StoredDocumentId)
            .OnDelete(DeleteBehavior.Restrict);

        // 状態と、確定の中身がそろっていることを、DBの側でも守る(Domain でも、確定は1回だけで、全部を入れる)
        builder.ToTable(table => table.HasCheckConstraint(
            StatusCheckName,
            "(status = 'Read' AND confirmed_by_user_id IS NULL AND confirmed_by_name IS NULL AND confirmed_at IS NULL"
            + " AND sales_order_id IS NULL AND stored_document_id IS NULL AND amendments IS NULL)"
            + " OR (status = 'Confirmed' AND confirmed_by_user_id IS NOT NULL AND confirmed_by_name IS NOT NULL"
            + " AND confirmed_at IS NOT NULL AND sales_order_id IS NOT NULL AND stored_document_id IS NOT NULL"
            + " AND amendments IS NOT NULL)"));

        // 一覧は、取り込んだ時刻の新しい順に出す
        builder.HasIndex(intake => intake.ReadAt);
        builder.UseXminAsConcurrencyToken();
    }
}
