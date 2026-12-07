using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TonyaKit.Domain.Audit;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

/// <summary>
/// 監査の記録。足すだけの表(行の書き換えと削除は、DBのトリガーが断る。マイグレーション AddAuditLogs)。
/// 書き換えないので、版(xmin)は持たない。
/// </summary>
internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.HasKey(log => log.Id);
        builder.Property(log => log.Id).ValueGeneratedNever();
        builder.Property(log => log.ActorName).HasMaxLength(AuditLog.ActorNameMaxLength);
        builder.Property(log => log.TargetType).HasConversion<string>().HasMaxLength(30);
        builder.Property(log => log.TargetNumber).HasMaxLength(AuditLog.TargetNumberMaxLength);
        builder.Property(log => log.Action).HasConversion<string>().HasMaxLength(30);

        // 前と後の中身は JSON。あとで中身でも探せるように、jsonb で持つ
        builder.Property(log => log.Before).HasColumnType("jsonb");
        builder.Property(log => log.After).HasColumnType("jsonb");

        // 探す画面(期1-4)で使う:何に(種類と Id)・いつ
        builder.HasIndex(log => new { log.TargetType, log.TargetId });
        builder.HasIndex(log => log.OccurredAt);
    }
}
