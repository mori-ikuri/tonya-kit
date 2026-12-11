using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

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

    /// <summary>
    /// いくつもの集まりを1つの文で読む読み出し(EF Core の知らせ MultipleCollectionIncludeWarning)を、
    /// 知らせ(Warning の記録)ではなく、例外にする。1つの文で読むと、集まりの数を掛けた数の行が返るので、
    /// 集まりごとに文を分ける(AsSplitQuery)のを忘れた読み出しを、テストでその口をはじめて通ったときに見つける。
    /// テスト(DBつき・筋書き)だけで使う。製品のアプリの既定は、知らせのまま(<see cref="DatabaseSettings"/>)。
    /// </summary>
    public static DbContextOptionsBuilder ThrowOnMultipleCollectionInclude(this DbContextOptionsBuilder builder) =>
        builder.ConfigureWarnings(warnings => warnings.Throw(RelationalEventId.MultipleCollectionIncludeWarning));
}
