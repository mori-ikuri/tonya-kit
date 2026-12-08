using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.HasKey(warehouse => warehouse.Id);
        builder.Property(warehouse => warehouse.Id).ValueGeneratedNever();
        builder.Property(warehouse => warehouse.Code).HasMaxLength(Warehouse.CodeMaxLength);
        builder.Property(warehouse => warehouse.Name).HasMaxLength(Warehouse.NameMaxLength);
        builder.HasIndex(warehouse => warehouse.Code).IsUnique();
        builder.UseXminAsConcurrencyToken();

        // 棚は、倉庫といっしょに読み出す
        builder.HasMany(warehouse => warehouse.Locations)
            .WithOne()
            .HasForeignKey(location => location.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(warehouse => warehouse.Locations).AutoInclude();
    }
}

internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.HasKey(location => location.Id);
        builder.Property(location => location.Id).ValueGeneratedNever();
        builder.Property(location => location.Code).HasMaxLength(Warehouse.CodeMaxLength);

        // 同じ倉庫の中で、棚のコードは重ならない
        builder.HasIndex(location => new { location.WarehouseId, location.Code }).IsUnique();
        builder.UseXminAsConcurrencyToken();
    }
}

/// <summary>
/// 在庫。商品 × 倉庫 × 棚ごとに1行。数を動かすときは、版(xmin)で、同じ時の書き換えのぶつかりを見つける
/// (ぶつかったら何も保存しないので、在庫の数と受け払いの合計は、ずれない)。
/// </summary>
internal sealed class StockLevelConfiguration : IEntityTypeConfiguration<StockLevel>
{
    /// <summary>引当の数の決まり(DBの側の守り)。</summary>
    public const string AllocatedQuantityCheckName = "ck_stock_levels_allocated_quantity";

    public void Configure(EntityTypeBuilder<StockLevel> builder)
    {
        // 引当の数は、0から在庫の数まで(在庫の数も、0より少なくならない)
        builder.ToTable(table => table.HasCheckConstraint(
            AllocatedQuantityCheckName, "allocated_quantity >= 0 AND allocated_quantity <= quantity"));
        builder.HasKey(level => level.Id);
        builder.Property(level => level.Id).ValueGeneratedNever();
        builder.Ignore(level => level.AvailableQuantity);
        builder.HasIndex(level => new { level.ProductId, level.WarehouseId, level.LocationId }).IsUnique();
        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(level => level.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>()
            .WithMany()
            .HasForeignKey(level => level.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>()
            .WithMany()
            .HasForeignKey(level => level.LocationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.UseXminAsConcurrencyToken();

        // 受け払いは、在庫の数を動かす操作が足す(Domain の中だけの口)。読み出すときは、いっしょには読まない
        builder.HasMany<StockMovement>("Movements")
            .WithOne()
            .HasForeignKey(movement => movement.StockLevelId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// 受け払い。足すだけの表(行の書き換えと削除・表を空にすることは、DBのトリガーが断る。
/// マイグレーション MakeStockMovementsAppendOnly)。
/// </summary>
internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.HasKey(movement => movement.Id);
        builder.Property(movement => movement.Id).ValueGeneratedNever();
        builder.Property(movement => movement.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(movement => movement.Note).HasMaxLength(StockMovement.NoteMaxLength);
        builder.HasIndex(movement => movement.OccurredAt);
    }
}
