using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using TonyaKit.Domain.Auth;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class DatabasePreparer(
    IDbContextFactory<TonyaKitDbContext> contextFactory,
    RoleManager<IdentityRole<Guid>> roleManager,
    SampleDataSeeder sampleDataSeeder,
    IHostEnvironment environment) : IDatabasePreparer
{
    public async Task<DatabasePreparation> PrepareAsync(CancellationToken cancellationToken = default)
    {
        var applied = await MigrateAsync(cancellationToken);
        await EnsureRolesAsync();

        // 見本の利用者と開発用のパスワードは、開発の環境のときだけ入れる
        var seedSampleData = environment.IsDevelopment();
        if (seedSampleData)
        {
            await sampleDataSeeder.SeedAsync(cancellationToken);
        }

        return new DatabasePreparation(applied, seedSampleData);
    }

    private async Task<IReadOnlyList<string>> MigrateAsync(CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // DBそのものがまだないときは、MigrateAsync が作る(作れる権限が要る)
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        await db.Database.MigrateAsync(cancellationToken);
        return pending;
    }

    /// <summary>役は、どの環境でも要る(見本データではない)ので、足りない分をここで入れる。</summary>
    private async Task EnsureRolesAsync()
    {
        foreach (var role in UserRole.All)
        {
            if (await roleManager.RoleExistsAsync(role))
            {
                continue;
            }

            var created = await roleManager.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.CreateVersion7() });
            created.ThrowIfFailed($"役「{role}」を入れられませんでした。");
        }
    }
}

internal static class IdentityResultExtensions
{
    /// <summary>Identity の操作が失敗していたら、思いがけない失敗として例外にする。</summary>
    public static void ThrowIfFailed(this IdentityResult result, string message)
    {
        if (!result.Succeeded)
        {
            var details = string.Join(" / ", result.Errors.Select(error => error.Code));
            throw new InvalidOperationException($"{message}({details})");
        }
    }
}
