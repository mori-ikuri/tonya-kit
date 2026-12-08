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

        // 明細は、受注といっしょに読み書きする(受注の一部として扱う)
        builder.OwnsMany(order => order.Lines, lines =>
        {
            // 引当と出荷済みは、0から数量まで(受注残 = 数量 − 引当 − 出荷済み が、0より少なくならない)
            lines.ToTable("sales_order_lines", table => table.HasCheckConstraint(
                LineQuantitiesCheckName,
                "allocated_quantity >= 0 AND shipped_quantity >= 0 AND allocated_quantity + shipped_quantity <= quantity"));
            lines.WithOwner().HasForeignKey("SalesOrderId");
            lines.HasKey(line => line.Id);
            lines.Property(line => line.Id).ValueGeneratedNever();
            lines.Property(line => line.UnitPrice).HasPrecision(12, 2);
            lines.Ignore(line => line.BackorderQuantity);
            lines.HasOne<Product>()
                .WithMany()
                .HasForeignKey(line => line.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
            lines.HasIndex("SalesOrderId", nameof(SalesOrderLine.LineNumber)).IsUnique();
        });
    }
}

internal sealed class ShipmentConfiguration : IEntityTypeConfiguration<Shipment>
{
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
    }
}
