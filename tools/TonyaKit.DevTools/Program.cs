using TonyaKit.DevTools;

// 開発のための小さな道具。使い方は、README の「動かし方」にある。
return args switch
{
    ["prepare-db", .. var rest] => await PrepareDbCommand.RunAsync(rest),
    ["start"] => await StartCommand.RunAsync(),
    ["add-stock", var productCode, var quantity, .. var rest] => await AddStockCommand.RunAsync(productCode, quantity, rest),
    _ => ShowUsage(),
};

static int ShowUsage()
{
    Console.Error.WriteLine(
        """
        使い方:
          dotnet run --project tools/TonyaKit.DevTools -- prepare-db
              DBを準備する(マイグレーションを当てる。開発の環境なら、見本データも入れる)
          dotnet run --project tools/TonyaKit.DevTools -- start
              3つのアプリ(事務・倉庫・取引先の窓口)を起こす。止めるときは Ctrl+C
          dotnet run --project tools/TonyaKit.DevTools -- add-stock <商品コード> <数量>
              在庫を、調整の受け払いとして足す(開発の環境だけ。例:add-stock P0001 24)
        """);
    return 1;
}
