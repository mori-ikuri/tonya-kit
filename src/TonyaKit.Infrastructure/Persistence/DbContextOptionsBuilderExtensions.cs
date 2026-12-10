using Microsoft.EntityFrameworkCore;

namespace TonyaKit.Infrastructure.Persistence;

internal static class DbContextOptionsBuilderExtensions
{
    /// <summary>
    /// PostgreSQL につなぎ、テーブルと列の名前を snake_case にする。
    /// トランザクションが要る印を立てた DbContext(作業のまとまりなど)の文が、トランザクションの外で走ったら止める見張りも付ける。
    /// </summary>
    public static DbContextOptionsBuilder UseTonyaKitNpgsql(this DbContextOptionsBuilder builder, string connectionString) =>
        builder
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(UnitOfWorkTransactionGuard.Instance);
}
