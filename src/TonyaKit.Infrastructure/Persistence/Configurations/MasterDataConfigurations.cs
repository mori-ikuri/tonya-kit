using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

internal sealed class CompanySettingsConfiguration : IEntityTypeConfiguration<CompanySettings>
{
    public void Configure(EntityTypeBuilder<CompanySettings> builder)
    {
        builder.HasKey(settings => settings.Id);
        builder.Property(settings => settings.Id).ValueGeneratedNever();
        builder.Property(settings => settings.CompanyName).HasMaxLength(200);
        builder.UseXminAsConcurrencyToken();
    }
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.HasKey(customer => customer.Id);
        builder.Property(customer => customer.Id).ValueGeneratedNever();
        builder.Property(customer => customer.Code).HasMaxLength(20);
        builder.Property(customer => customer.Name).HasMaxLength(200);
        builder.HasIndex(customer => customer.Code).IsUnique();
        builder.UseXminAsConcurrencyToken();
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.HasKey(product => product.Id);
        builder.Property(product => product.Id).ValueGeneratedNever();
        builder.Property(product => product.Code).HasMaxLength(20);
        builder.Property(product => product.Name).HasMaxLength(200);
        builder.Property(product => product.TaxCategory).HasConversion<string>().HasMaxLength(20);
        builder.Property(product => product.UnitPrice).HasPrecision(12, 2);
        builder.HasIndex(product => product.Code).IsUnique();
        builder.UseXminAsConcurrencyToken();
    }
}
