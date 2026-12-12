using TonyaKit.SampleDocuments;

// 見本の注文書(PDF と PNG)を作る道具。使い方は、src/TonyaKit.Infrastructure/SampleData/OrderDocuments/README.md にある。
return args switch
{
    [var fontFile] when !fontFile.StartsWith('-') => await MakeCommand.RunAsync(fontFile),
    _ => ShowUsage(),
};

static int ShowUsage()
{
    Console.Error.WriteLine(
        """
        使い方(リポジトリのいちばん上のフォルダで打つ):
          dotnet run --project tools/TonyaKit.SampleDocuments -- <Noto Sans JP の字体のファイル>
              見本の注文書(PDF と PNG)を、渡された字体のファイル(NotoSansJP-Regular.otf)で作り直し、
              見本の読み取り役の答え(*.answer.json)の SHA-256 を書き換える
        """);
    return 1;
}
