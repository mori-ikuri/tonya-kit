using TonyaKit.DevTools;

// 開発のための小さな道具。使い方は、README の「動かし方」にある。
return args switch
{
    ["prepare-db", .. var rest] => await PrepareDbCommand.RunAsync(rest),
    ["start"] => await StartCommand.RunAsync(),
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
        """);
    return 1;
}
