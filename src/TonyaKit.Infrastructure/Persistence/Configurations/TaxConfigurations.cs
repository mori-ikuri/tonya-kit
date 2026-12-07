using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

internal sealed class TaxRateConfiguration : IEntityTypeConfiguration<TaxRate>
{
    public void Configure(EntityTypeBuilder<TaxRate> builder)
    {
        builder.HasKey(rate => rate.Id);
        builder.Property(rate => rate.Id).ValueGeneratedNever();
        builder.Property(rate => rate.TaxCategory).HasConversion<string>().HasMaxLength(20);
        builder.Property(rate => rate.Percent).HasPrecision(5, 2);

        // 同じ区分・同じ開始日の税率は、1つだけ(どちらを使うか決められなくなるため)
        builder.HasIndex(rate => new { rate.TaxCategory, rate.EffectiveFrom }).IsUnique();
    }
}
