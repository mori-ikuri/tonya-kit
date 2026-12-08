using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TonyaKit.Application;
using TonyaKit.Application.Inventory;
using TonyaKit.Infrastructure;

namespace TonyaKit.DevTools;

/// <summary>
/// 在庫を、調整の受け払いとして足す(add-stock 商品コード 数量)。開発の環境だけで動く。
/// アプリと同じ口(Application の StockService)を通すので、在庫の数と受け払いの合計は、ずれない。
/// 筋書きのテストでは、入荷の代わりに使う(入荷は期2)。
/// 足した商品に受注残があれば、古い受注から順に引き当て直す(期1-2)。
/// </summary>
internal static class AddStockCommand
{
    /// <summary>受け払いに残すメモ。道具で足した分だと分かるようにする。</summary>
    public const string Note = "開発の道具(add-stock)で足した";

    public static async Task<int> RunAsync(string productCode, string quantityText, string[] args)
    {
        if (!int.TryParse(quantityText, NumberStyles.None, CultureInfo.InvariantCulture, out var quantity) || quantity < 1)
        {
            Console.Error.WriteLine($"数量は、1以上の整数で入れてください(入れた値:{quantityText})。");
            return 1;
        }

        try
        {
            var builder = Host.CreateApplicationBuilder(args);

            // 本番の在庫を、道具で動かさないように、開発の環境のほかでは何もしない
            if (!builder.Environment.IsDevelopment())
            {
                Console.Error.WriteLine(
                    $"add-stock は、開発の環境(Development)でだけ動きます(今の環境:{builder.Environment.EnvironmentName})。");
                return 1;
            }

            // 結果だけを出す(EF Core の記録は止める。本当の失敗は例外で届く)
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
            builder.Services.AddTonyaKitApplication();
            builder.Services.AddTonyaKitInfrastructure(builder.Configuration, builder.Environment);

            using var host = builder.Build();
            await using var scope = host.Services.CreateAsyncScope();
            var stock = scope.ServiceProvider.GetRequiredService<StockService>();
            var added = await stock.AddStockAsync(productCode, quantity, Note);
            if (added.IsFailure)
            {
                Console.Error.WriteLine($"在庫を足せませんでした。{added.Error.Message}");
                return 1;
            }

            var result = added.Value;
            Console.WriteLine(
                $"在庫を足しました。商品 {result.ProductCode} を {quantity} 足し、" +
                $"倉庫 {result.WarehouseCode} の棚 {result.LocationCode} の在庫は {result.Quantity}(使える在庫 {result.AvailableQuantity})です。");

            // 受注残があった受注には、古い順に引き当て直した(出荷待ちの出荷に載る)
            foreach (var order in result.Reallocated)
            {
                Console.WriteLine(
                    $"受注 {order.SalesOrderNumber} の受注残に {order.Quantity} 引き当てました。出荷待ちの出荷は {order.ShipmentNumber} です。");
            }

            return 0;
        }
        catch (Exception exception)
        {
            // 思いがけない失敗(DBにつながらない、など)。接続先の値は、パスワードを含むので出さない
            Console.Error.WriteLine("在庫を足せませんでした。");
            for (var current = exception; current is not null; current = current.InnerException)
            {
                Console.Error.WriteLine($"  {current.GetType().Name}: {current.Message}");
            }

            Console.Error.WriteLine(
                "先に prepare-db でDBを準備したかと、接続先(構成の ConnectionStrings:Default)を確かめてください。くわしくは README の「動かし方」にあります。");
            return 1;
        }
    }
}
