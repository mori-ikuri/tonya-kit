using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

internal sealed class CompanySettingsConfiguration : IEntityTypeConfiguration<CompanySettings>
{
    /// <summary>
    /// 会社の設定を、DBの側でも1行だけにする索引(どの行でも同じ値 true の上の、一意の索引)。
    /// まだ会社の設定が無いときに、2人が同じ時に初めて保存すると、あとの人の保存を、この索引が断る。
    /// 式の索引は EF Core のモデルに書けないので、マイグレーション MakeCompanySettingsSingleRow で、SQLで作る。
    /// </summary>
    public const string SingleRowIndexName = "ix_company_settings_single_row";

    public void Configure(EntityTypeBuilder<CompanySettings> builder)
    {
        builder.HasKey(settings => settings.Id);
        builder.Property(settings => settings.Id).ValueGeneratedNever();
        builder.Property(settings => settings.CompanyName).HasMaxLength(CompanySettings.CompanyNameMaxLength);
        builder.Property(settings => settings.Address).HasMaxLength(CompanySettings.AddressMaxLength);
        builder.Property(settings => settings.Phone).HasMaxLength(CompanySettings.PhoneMaxLength);
        builder.Property(settings => settings.RegistrationNumber).HasMaxLength(RegistrationNumberRule.Length);
        builder.Property(settings => settings.RoundingMode).HasConversion<string>().HasMaxLength(20);
        builder.UseXminAsConcurrencyToken();
    }
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    /// <summary>月の中の日は、1〜28 か、末日の 31 の数で持つ。</summary>
    private static readonly ValueConverter<DayOfMonth, int> DayOfMonthConverter =
        new(day => day.Value, value => DayOfMonth.FromValue(value));

    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.HasKey(customer => customer.Id);
        builder.Property(customer => customer.Id).ValueGeneratedNever();
        builder.Property(customer => customer.Code).HasMaxLength(20);
        builder.Property(customer => customer.Name).HasMaxLength(200);
        builder.Property(customer => customer.BillingAddress).HasMaxLength(Customer.BillingAddressMaxLength);
        builder.Property(customer => customer.BillingMethod).HasConversion<string>().HasMaxLength(20);
        builder.Property(customer => customer.ClosingDay).HasConversion(DayOfMonthConverter);

        // 回収の期日は、得意先の表の2つの列に持つ
        builder.ComplexProperty(customer => customer.CollectionDue, due =>
        {
            due.Property(collection => collection.MonthsAfter).HasColumnName("collection_months_after");
            due.Property(collection => collection.Day).HasConversion(DayOfMonthConverter).HasColumnName("collection_day");
        });

        builder.HasIndex(customer => customer.Code).IsUnique();
        builder.UseXminAsConcurrencyToken();

        // 納品先は、得意先といっしょに読み出す。ほかの伝票(受注など)からも、Id で指せるように、別の表にする
        builder.HasMany(customer => customer.ShipTos)
            .WithOne()
            .HasForeignKey(shipTo => shipTo.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(customer => customer.ShipTos).AutoInclude();
    }
}

internal sealed class ShipToConfiguration : IEntityTypeConfiguration<ShipTo>
{
    public void Configure(EntityTypeBuilder<ShipTo> builder)
    {
        builder.HasKey(shipTo => shipTo.Id);
        builder.Property(shipTo => shipTo.Id).ValueGeneratedNever();
        builder.Property(shipTo => shipTo.Name).HasMaxLength(ShipTo.NameMaxLength);
        builder.Property(shipTo => shipTo.Address).HasMaxLength(ShipTo.AddressMaxLength);
        builder.Property(shipTo => shipTo.Phone).HasMaxLength(ShipTo.PhoneMaxLength);
        builder.UseXminAsConcurrencyToken();
    }
}

internal sealed class CustomerPriceConfiguration : IEntityTypeConfiguration<CustomerPrice>
{
    public void Configure(EntityTypeBuilder<CustomerPrice> builder)
    {
        builder.HasKey(price => price.Id);
        builder.Property(price => price.Id).ValueGeneratedNever();
        builder.Property(price => price.UnitPrice).HasPrecision(12, 2);

        // 得意先と商品の組み合わせごとに、1つだけ
        builder.HasIndex(price => new { price.CustomerId, price.ProductId }).IsUnique();
        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(price => price.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(price => price.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.UseXminAsConcurrencyToken();
    }
}

/// <summary>呼び名の表(得意先の書き方 → 自社の商品。期1-4)。注文書の取り込みの確定で、作ったり変えたりする。</summary>
internal sealed class CustomerProductAliasConfiguration : IEntityTypeConfiguration<CustomerProductAlias>
{
    /// <summary>
    /// 得意先ごとに、同じ書き方は1つだけ。2人が同じ時に、同じ得意先の同じ書き方を覚えようとすると(別々の取り込みの確定)、
    /// あとの人の保存を、この索引が断る(「ぶつかった」になる)。この一意の索引の名前。
    /// </summary>
    public const string WrittenNameIndexName = "ix_customer_product_aliases_customer_id_written_name";

    public void Configure(EntityTypeBuilder<CustomerProductAlias> builder)
    {
        builder.HasKey(alias => alias.Id);
        builder.Property(alias => alias.Id).ValueGeneratedNever();
        builder.Property(alias => alias.WrittenName).HasMaxLength(CustomerProductAlias.WrittenNameMaxLength);
        builder.HasIndex(alias => new { alias.CustomerId, alias.WrittenName })
            .IsUnique()
            .HasDatabaseName(WrittenNameIndexName);
        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(alias => alias.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(alias => alias.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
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
