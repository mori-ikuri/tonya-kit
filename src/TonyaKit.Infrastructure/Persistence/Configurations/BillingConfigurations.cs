using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    /// <summary>請求書の行・税率ごとの合計・入れた売上が、どの請求書のものかを持つ、影の項目の名前。</summary>
    public const string InvoiceIdPropertyName = "InvoiceId";

    /// <summary>請求書の番号は、1つの請求書だけ。この一意の索引の名前。</summary>
    public const string NumberIndexName = "ix_invoices_number";

    /// <summary>取り消していない締めの請求書は、得意先と締めの日ごとに1枚(DBの側の守り)。この一意の索引の名前。</summary>
    public const string IssuedClosingIndexName = "ix_invoices_issued_closing";

    /// <summary>同じ売上は、取り消していない2枚の請求書に入らない(DBの側の守り。docs/phase-1.md 1-3 の「始める前に決めること」の4つめの決定)。この一意の索引の名前。</summary>
    public const string ActiveSaleIndexName = "ix_invoice_sales_active_sale";

    /// <summary>請求書の番号の長さ(取り消した前の請求書の番号を写す列も、同じ長さ)。</summary>
    private const int NumberMaxLength = 20;

    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.HasKey(invoice => invoice.Id);
        builder.Property(invoice => invoice.Id).ValueGeneratedNever();
        builder.Property(invoice => invoice.Number).HasMaxLength(NumberMaxLength);
        builder.HasIndex(invoice => invoice.Number).IsUnique().HasDatabaseName(NumberIndexName);
        builder.Property(invoice => invoice.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(invoice => invoice.BillingMethod).HasConversion<string>().HasMaxLength(20);
        builder.Property(invoice => invoice.IssuerName).HasMaxLength(CompanySettings.CompanyNameMaxLength);
        builder.Property(invoice => invoice.IssuerAddress).HasMaxLength(CompanySettings.AddressMaxLength);
        builder.Property(invoice => invoice.IssuerPhone).HasMaxLength(CompanySettings.PhoneMaxLength);
        builder.Property(invoice => invoice.RegistrationNumber).HasMaxLength(RegistrationNumberRule.Length);
        builder.Property(invoice => invoice.CustomerName).HasMaxLength(200);
        builder.Property(invoice => invoice.BillingAddress).HasMaxLength(Customer.BillingAddressMaxLength);
        builder.Property(invoice => invoice.RoundingMode).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(invoice => invoice.TaxableAmount);
        builder.Ignore(invoice => invoice.TaxAmount);
        builder.Ignore(invoice => invoice.TotalAmount);

        // 締め請求だけが、締めの日と期間の初めの日を持つ。取消だけが、取り消した時刻を持つ(DBの側でも守る)
        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "ck_invoices_period",
                "(billing_method = 'Closing' AND closing_date IS NOT NULL AND period_start IS NOT NULL)"
                + " OR (billing_method = 'PerSale' AND closing_date IS NULL AND period_start IS NULL)");
            table.HasCheckConstraint(
                "ck_invoices_cancelled",
                "(status = 'Issued' AND cancelled_at IS NULL) OR (status = 'Cancelled' AND cancelled_at IS NOT NULL)");
        });

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(invoice => invoice.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(invoice => invoice.CustomerId);
        builder.HasIndex(invoice => new { invoice.CustomerId, invoice.ClosingDate }, IssuedClosingIndexName)
            .IsUnique()
            .HasFilter("status = 'Issued' AND billing_method = 'Closing'")
            .HasDatabaseName(IssuedClosingIndexName);
        builder.HasOne<Invoice>()
            .WithMany()
            .HasForeignKey(invoice => invoice.ReplacesInvoiceId)
            .OnDelete(DeleteBehavior.Restrict);

        // 出し直した請求書は、取り消した前の請求書の番号も写して持つ(写しに載せる。1-4)。
        // 前からある出し直しの行は、埋めない(その写しにも載っていない)ので、空を許す
        builder.Property(invoice => invoice.ReplacesInvoiceNumber).HasMaxLength(NumberMaxLength);

        // 写しは、書類の保存に入れた書類を指す(写し1つは、請求書1枚だけのもの。書類は消せないので、指す先は無くならない)。
        // どの請求書にも要る(列は必須で、既定の値は持たない。1-4)
        builder.HasOne<StoredDocument>()
            .WithMany()
            .HasForeignKey(invoice => invoice.CopyDocumentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(invoice => invoice.CopyDocumentId).IsUnique();
        builder.UseXminAsConcurrencyToken();

        // 行・税率ごとの合計・入れた売上は、請求書といっしょに読み書きする(請求書の一部として扱う)
        builder.OwnsMany(invoice => invoice.Lines, lines =>
        {
            lines.ToTable("invoice_lines");
            lines.WithOwner().HasForeignKey(InvoiceIdPropertyName);
            lines.HasKey(line => line.Id);
            lines.Property(line => line.Id).ValueGeneratedNever();
            lines.Property(line => line.SaleNumber).HasMaxLength(20);
            lines.Property(line => line.SaleKind).HasConversion<string>().HasMaxLength(20);
            lines.Property(line => line.OriginalSaleNumber).HasMaxLength(20);
            lines.Property(line => line.ProductCode).HasMaxLength(20);
            lines.Property(line => line.ProductName).HasMaxLength(200);
            lines.Property(line => line.UnitPrice).HasPrecision(12, 2);

            // 金額は円の整数(売上の明細と同じ桁)
            lines.Property(line => line.Amount).HasPrecision(20, 0);
            lines.Property(line => line.TaxCategory).HasConversion<string>().HasMaxLength(20);
            lines.Property(line => line.TaxPercent).HasPrecision(5, 2);
            lines.Ignore(line => line.IsReducedRate);
            lines.HasOne<Sale>()
                .WithMany()
                .HasForeignKey(line => line.SaleId)
                .OnDelete(DeleteBehavior.Restrict);
            lines.HasIndex(InvoiceIdPropertyName, nameof(InvoiceLine.LineNumber)).IsUnique();
        });

        builder.OwnsMany(invoice => invoice.TaxSummaries, summaries =>
        {
            summaries.ToTable("invoice_tax_summaries");
            summaries.WithOwner().HasForeignKey(InvoiceIdPropertyName);
            summaries.HasKey(summary => summary.Id);
            summaries.Property(summary => summary.Id).ValueGeneratedNever();
            summaries.Property(summary => summary.TaxCategory).HasConversion<string>().HasMaxLength(20);
            summaries.Property(summary => summary.TaxPercent).HasPrecision(5, 2);
            summaries.Property(summary => summary.TaxableAmount).HasPrecision(20, 0);
            summaries.Property(summary => summary.TaxAmount).HasPrecision(20, 0);
            summaries.HasIndex(InvoiceIdPropertyName, nameof(InvoiceTaxSummary.TaxCategory), nameof(InvoiceTaxSummary.TaxPercent))
                .IsUnique();
        });

        builder.OwnsMany(invoice => invoice.Sales, sales =>
        {
            sales.ToTable("invoice_sales");
            sales.WithOwner().HasForeignKey(InvoiceIdPropertyName);
            sales.HasKey(InvoiceIdPropertyName, nameof(InvoiceSale.SaleId));
            sales.HasOne<Sale>()
                .WithMany()
                .HasForeignKey(sale => sale.SaleId)
                .OnDelete(DeleteBehavior.Restrict);
            sales.HasIndex(sale => sale.SaleId);
            sales.HasIndex(sale => sale.SaleId, ActiveSaleIndexName)
                .IsUnique()
                .HasFilter("NOT is_cancelled")
                .HasDatabaseName(ActiveSaleIndexName);
        });
    }
}

internal sealed class InvoiceNumberCounterConfiguration : IEntityTypeConfiguration<InvoiceNumberCounter>
{
    public void Configure(EntityTypeBuilder<InvoiceNumberCounter> builder)
    {
        builder.HasKey(counter => counter.Id);
        builder.Property(counter => counter.Id).ValueGeneratedNever();

        // 番号の行は1行だけ(Id は決まった値)。行は、マイグレーションで入れる
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_invoice_number_counters_single_row", $"id = {InvoiceNumberCounter.SingletonId}"));
        builder.UseXminAsConcurrencyToken();
    }
}

internal sealed class CustomerPaymentConfiguration : IEntityTypeConfiguration<CustomerPayment>
{
    /// <summary>消込の行が、どの入金のものかを持つ、影の項目の名前。</summary>
    public const string CustomerPaymentIdPropertyName = "CustomerPaymentId";

    /// <summary>入金の番号は、1つの入金だけ。この一意の索引の名前。</summary>
    public const string NumberIndexName = "ix_customer_payments_number";

    /// <summary>
    /// 得意先ごとの入金の連番は、1つの入金だけ(同じ得意先の入金の登録が重なったら、あとの保存を断る)。この一意の索引の名前。
    /// </summary>
    public const string CustomerSequenceIndexName = "ix_customer_payments_customer_sequence";

    /// <summary>金額の桁(円の整数。12桁まで。<see cref="CustomerPayment.MaxAmount"/>)。</summary>
    private const int AmountPrecision = 12;

    public void Configure(EntityTypeBuilder<CustomerPayment> builder)
    {
        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Id).ValueGeneratedNever();
        builder.Property(payment => payment.Number).HasMaxLength(20);
        builder.HasIndex(payment => payment.Number).IsUnique().HasDatabaseName(NumberIndexName);
        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(payment => payment.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(payment => new { payment.CustomerId, payment.CustomerSequence }, CustomerSequenceIndexName)
            .IsUnique()
            .HasDatabaseName(CustomerSequenceIndexName);
        builder.Property(payment => payment.ReceivedAmount).HasPrecision(AmountPrecision, 0);
        builder.Property(payment => payment.CarryForwardUsed).HasPrecision(AmountPrecision, 0);
        builder.Property(payment => payment.DifferenceKind).HasConversion<string>().HasMaxLength(20);
        builder.Property(payment => payment.DifferenceAmount).HasPrecision(AmountPrecision, 0);
        builder.Property(payment => payment.RecordedByName).HasMaxLength(AuditLog.ActorNameMaxLength);
        builder.Ignore(payment => payment.AppliedAmount);

        // 金額は0以上で、入金額か繰り越しを使った額のどちらかがある。差額は、種類があれば1以上、無ければ0(DBの側でも守る)。
        // 種類が空のときの「IN」は、真でも偽でもなく空になり、CHECK は空を通すので、空でないことも書く
        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "ck_customer_payments_amounts",
                "received_amount >= 0 AND carry_forward_used >= 0 AND difference_amount >= 0"
                + " AND received_amount + carry_forward_used > 0 AND customer_sequence > 0");
            table.HasCheckConstraint(
                "ck_customer_payments_difference",
                "(difference_kind IS NULL AND difference_amount = 0)"
                + " OR (difference_kind IS NOT NULL AND difference_kind IN ('Fee', 'Discount', 'CarryForward') AND difference_amount > 0)");
        });

        // 消込の行は、入金といっしょに足す(入金の一部として扱う)。1つの入金の中で、同じ請求書は1回まで(主キー)
        builder.OwnsMany(payment => payment.Applications, applications =>
        {
            applications.ToTable(
                "customer_payment_applications",
                table => table.HasCheckConstraint("ck_customer_payment_applications_amount", "amount > 0"));
            applications.WithOwner().HasForeignKey(CustomerPaymentIdPropertyName);
            applications.HasKey(CustomerPaymentIdPropertyName, nameof(PaymentApplication.InvoiceId));
            applications.Property(application => application.Amount).HasPrecision(AmountPrecision, 0);
            applications.HasOne<Invoice>()
                .WithMany()
                .HasForeignKey(application => application.InvoiceId)
                .OnDelete(DeleteBehavior.Restrict);
            applications.HasIndex(application => application.InvoiceId);
        });
    }
}

internal sealed class ReceivableVersionConfiguration : IEntityTypeConfiguration<ReceivableVersion>
{
    /// <summary>
    /// 売掛の版の行は、得意先ごとに1行(主キーは、得意先の Id)。同じ得意先の行を、2つの作業が同じ時にはじめて作ると、
    /// あとの保存を、この主キーが断る。この主キーの名前。
    /// </summary>
    public const string PrimaryKeyName = "pk_receivable_versions";

    public void Configure(EntityTypeBuilder<ReceivableVersion> builder)
    {
        builder.HasKey(version => version.CustomerId).HasName(PrimaryKeyName);
        builder.Property(version => version.CustomerId).ValueGeneratedNever();
        builder.HasOne<Customer>()
            .WithOne()
            .HasForeignKey<ReceivableVersion>(version => version.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        // 行は、その得意先で、はじめて要るときに足す(マイグレーションでは入れない)。
        // 足すだけの表ではない(進めるたびに書き換える)。数に意味は無いので、DBのトリガーの守りも付けない
        builder.UseXminAsConcurrencyToken();
    }
}
