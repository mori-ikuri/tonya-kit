using Microsoft.EntityFrameworkCore;

namespace TonyaKit.Infrastructure.Persistence;

internal static class DbContextOptionsBuilderExtensions
{
    /// <summary>PostgreSQL につなぎ、テーブルと列の名前を snake_case にする。</summary>
    public static DbContextOptionsBuilder UseTonyaKitNpgsql(this DbContextOptionsBuilder builder, string connectionString) =>
        builder
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention();
}
