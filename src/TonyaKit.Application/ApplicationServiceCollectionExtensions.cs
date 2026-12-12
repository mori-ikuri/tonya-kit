using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TonyaKit.Application.Audit;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Home;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Application.Sales;

namespace TonyaKit.Application;

public static class ApplicationServiceCollectionExtensions
{
    /// <summary>ユースケースを登録する。外への口の実装は、Infrastructure が登録する。</summary>
    public static IServiceCollection AddTonyaKitApplication(this IServiceCollection services)
    {
        // 今の時刻は、かならず TimeProvider から取る(テストで時計を差し替えられるように)
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<SalesOrderService>();
        services.AddScoped<ShipmentService>();
        services.AddScoped<SaleService>();
        services.AddScoped<PartnerOrderService>();
        services.AddScoped<MasterDataService>();
        services.AddScoped<CompanySettingsService>();
        services.AddScoped<StoredDocumentService>();
        services.AddScoped<StockService>();
        services.AddScoped<InvoiceService>();
        services.AddScoped<CustomerPaymentService>();
        services.AddScoped<OrderIntakeService>();
        services.AddScoped<AuditLogService>();
        services.AddScoped<HomeService>();

        return services;
    }
}
