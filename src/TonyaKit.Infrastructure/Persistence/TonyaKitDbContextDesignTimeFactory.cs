using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>
/// マイグレーションを作る道具(dotnet ef)が使う入口。
/// マイグレーションを作るだけならDBにはつながないので、開発用の既定の接続先を渡しておく。
/// </summary>
internal sealed class TonyaKitDbContextDesignTimeFactory : IDesignTimeDbContextFactory<TonyaKitDbContext>
{
    public TonyaKitDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<TonyaKitDbContext>();
        builder.UseTonyaKitNpgsql(DevelopmentDefaults.ConnectionString);
        return new TonyaKitDbContext(builder.Options);
    }
}
