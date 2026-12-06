using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TonyaKit.Infrastructure;

namespace TonyaKit.DevTools;

/// <summary>
/// DBを準備する(マイグレーションを当てる。開発の環境なら、見本データも入れる)。
/// 3つのアプリを起こす順番に頼らないように、アプリとは別の命令にしている。何度打っても同じ結果になる。
/// </summary>
internal static class PrepareDbCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var builder = Host.CreateApplicationBuilder(args);

            // 結果だけを出す。EF Core の記録は止める。
            // 初めてのときは、まだないDBや表を探して「失敗」の記録が出るが、それは正しい動きで、初めての人が迷うため。
            // 本当の失敗は例外で届くので、下でまとめて出す。
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
            builder.Services.AddTonyaKitInfrastructure(builder.Configuration, builder.Environment);

            using var host = builder.Build();
            await using var scope = host.Services.CreateAsyncScope();
            var preparer = scope.ServiceProvider.GetRequiredService<IDatabasePreparer>();
            var result = await preparer.PrepareAsync();

            Console.WriteLine($"DBを準備しました(環境:{builder.Environment.EnvironmentName})。");
            Console.WriteLine(result.AppliedMigrations.Count == 0
                ? "  マイグレーション:新しく当てるものは、ありませんでした。"
                : $"  マイグレーション:{result.AppliedMigrations.Count}件を当てました({string.Join("、", result.AppliedMigrations)})。");
            Console.WriteLine(result.SampleDataSeeded
                ? "  見本データ:入っています(足りない分だけ足しました)。"
                : "  見本データ:入れていません(開発の環境のときだけ入れます)。");
            return 0;
        }
        catch (Exception exception)
        {
            // 思いがけない失敗(DBにつながらない、など)。接続先の値は、パスワードを含むので出さない
            Console.Error.WriteLine("DBを準備できませんでした。");
            for (var current = exception; current is not null; current = current.InnerException)
            {
                Console.Error.WriteLine($"  {current.GetType().Name}: {current.Message}");
            }

            Console.Error.WriteLine(
                "PostgreSQL が起きているかと、接続先(構成の ConnectionStrings:Default)を確かめてください。くわしくは README の「動かし方」にあります。");
            return 1;
        }
    }
}
