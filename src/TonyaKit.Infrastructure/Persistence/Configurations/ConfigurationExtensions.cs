using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

internal static class ConfigurationExtensions
{
    /// <summary>
    /// 更新のぶつかりを、PostgreSQL の xmin(行が最後に書き換えられた取引の番号)で見つける。
    /// 読み出したときの xmin と違っていたら、保存は失敗する(楽観的な制御)。
    /// </summary>
    public static void UseXminAsConcurrencyToken<T>(this EntityTypeBuilder<T> builder)
        where T : class
    {
        builder.Property<uint>("Version")
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .IsRowVersion();
    }
}
