using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

internal sealed class SalesOrderConfiguration : IEntityTypeConfiguration<SalesOrder>
{
    /// <summary>明細の、引当と出荷済みの数の決まり(DBの側の守り)。</summary>
    public const string LineQuantitiesCheckName = "ck_sales_order_lines_quantities";

    public void Configure(EntityTypeBuilder<SalesOrder> builder)
    {
        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).ValueGeneratedNever();
        builder.Property(order => order.Number).HasMaxLength(20);
        builder.Property(order => order.Status).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(order => order.Number).IsUnique();
        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(order => order.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        // 納品先は、確定には要るが、期1-1までに確定した受注には無いので、DBでは空を許す
        builder.HasOne<ShipTo>()
            .WithMany()
            .HasForeignKey(order => order.ShipToId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.UseXminAsConcurrencyToken();
        builder.Ignore(order => order.IsOpen);
        builder.Ignore(order => order.HasBackorder);

        // 明細は、受注といっしょに読み書きする(受注の一部として扱う)。
        // 出荷の明細から指せるように、明細は受注に持たれる型ではなく、ふつうの表にする(期1-2)
        builder.HasMany(order => order.Lines)
            .WithOne()
            .HasForeignKey(SalesOrderLineConfiguration.SalesOrderIdPropertyName)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(order => order.Lines).AutoInclude();
    }
}

internal sealed class SalesOrderLineConfiguration : IEntityTypeConfiguration<SalesOrderLine>
{
    /// <summary>明細が、どの受注のものかを持つ、影の項目の名前。</summary>
    public const string SalesOrderIdPropertyName = "SalesOrderId";

    public void Configure(EntityTypeBuilder<SalesOrderLine> builder)
    {
        // 引当と出荷済みは、0から数量まで(受注残 = 数量 − 引当 − 出荷済み が、0より少なくならない)
        builder.ToTable("sales_order_lines", table => table.HasCheckConstraint(
            SalesOrderConfiguration.LineQuantitiesCheckName,
            "allocated_quantity >= 0 AND shipped_quantity >= 0 AND allocated_quantity + shipped_quantity <= quantity"));
        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();
        builder.Property(line => line.UnitPrice).HasPrecision(12, 2);
        builder.Ignore(line => line.BackorderQuantity);
        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(line => line.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(SalesOrderIdPropertyName, nameof(SalesOrderLine.LineNumber)).IsUnique();
    }
}

internal sealed class ShipmentConfiguration : IEntityTypeConfiguration<Shipment>
{
    /// <summary>出荷の明細が、どの出荷のものかを持つ、影の項目の名前。</summary>
    public const string ShipmentIdPropertyName = "ShipmentId";

    /// <summary>出荷の明細の数は、1以上(DBの側の守り)。</summary>
    public const string LineQuantityCheckName = "ck_shipment_lines_quantity";

    public void Configure(EntityTypeBuilder<Shipment> builder)
    {
        builder.HasKey(shipment => shipment.Id);
        builder.Property(shipment => shipment.Id).ValueGeneratedNever();
        builder.Property(shipment => shipment.Number).HasMaxLength(20);
        builder.Property(shipment => shipment.Status).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(shipment => shipment.Number).IsUnique();
        builder.HasIndex(shipment => shipment.Status);
        builder.HasOne<SalesOrder>()
            .WithMany()
            .HasForeignKey(shipment => shipment.SalesOrderId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.UseXminAsConcurrencyToken();

        // 明細は、出荷といっしょに読み書きする(出荷の一部として扱う)。受注の明細を指す
        builder.OwnsMany(shipment => shipment.Lines, lines =>
        {
            lines.ToTable("shipment_lines", table => table.HasCheckConstraint(LineQuantityCheckName, "quantity > 0"));
            lines.WithOwner().HasForeignKey(ShipmentIdPropertyName);
            lines.HasKey(line => line.Id);
            lines.Property(line => line.Id).ValueGeneratedNever();
            lines.HasOne<SalesOrderLine>()
                .WithMany()
                .HasForeignKey(line => line.SalesOrderLineId)
                .OnDelete(DeleteBehavior.Restrict);
            lines.HasIndex(ShipmentIdPropertyName, nameof(ShipmentLine.LineNumber)).IsUnique();
        });
    }
}
