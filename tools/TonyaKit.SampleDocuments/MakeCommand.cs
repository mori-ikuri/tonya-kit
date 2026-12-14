using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Playwright;

namespace TonyaKit.SampleDocuments;

/// <summary>
/// 見本の注文書を作り直す。注文書の HTML に、渡された字体のファイルを埋め込み、ブラウザで PDF と PNG にして見本の置き場所に書き、
/// 見本の読み取り役の答えの files の SHA-256 を、作ったファイルのハッシュに書き換える(答えのほかの所は変えない)。
/// 置き場所は、リポジトリのいちばん上(TonyaKit.slnx のあるフォルダ)を、いまのフォルダから上へたどって見つける。
/// </summary>
internal static class MakeCommand
{
    public static async Task<int> RunAsync(string fontFile)
    {
        if (!File.Exists(fontFile))
        {
            Console.Error.WriteLine($"字体のファイルが見つかりません({fontFile})。");
            return 1;
        }

        var root = FindRepositoryRoot();
        if (root is null)
        {
            Console.Error.WriteLine("リポジトリの場所が分かりませんでした(TonyaKit.slnx が見つかりません)。リポジトリの中のフォルダで打ってください。");
            return 1;
        }

        var directory = Path.Combine(root, SampleOrderDocument.RelativeDirectory);
        var answerPath = Path.Combine(directory, SampleOrderDocument.AnswerFileName);
        if (!File.Exists(answerPath))
        {
            Console.Error.WriteLine(
                $"見本の読み取り役の答えが見つかりません({Path.Combine(SampleOrderDocument.RelativeDirectory, SampleOrderDocument.AnswerFileName)})。");
            return 1;
        }

        try
        {
            var document = await OrderDocumentRenderer.RenderAsync(SampleOrderDocument.Html(await File.ReadAllBytesAsync(fontFile)));
            var pdfHash = Sha256Hex(document.Pdf);
            var pngHash = Sha256Hex(document.Png);
            var answer = AnswerFile.ReplaceHashes(
                await File.ReadAllBytesAsync(answerPath),
                new Dictionary<string, string>
                {
                    [SampleOrderDocument.PdfFileName] = pdfHash,
                    [SampleOrderDocument.PngFileName] = pngHash,
                });

            // 3つとも作れてから書く(作る途中で止まったときに、ファイルと答えのハッシュが食い違わないように)
            await File.WriteAllBytesAsync(Path.Combine(directory, SampleOrderDocument.PdfFileName), document.Pdf);
            await File.WriteAllBytesAsync(Path.Combine(directory, SampleOrderDocument.PngFileName), document.Png);
            await File.WriteAllBytesAsync(answerPath, answer);

            Console.WriteLine($"見本の注文書を作り直しました({SampleOrderDocument.RelativeDirectory})。");
            Console.WriteLine($"  {SampleOrderDocument.PdfFileName}  {document.Pdf.Length} バイト  SHA-256 {pdfHash}");
            Console.WriteLine($"  {SampleOrderDocument.PngFileName}  {document.Png.Length} バイト  SHA-256 {pngHash}");
            Console.WriteLine($"  {SampleOrderDocument.AnswerFileName}  files の sha256 を、上の2つに書き換えました");
            Console.WriteLine("答えはアプリに埋め込むので、ビルドし直してから、DBつきのテストを通してください。埋め込んだ字体は、pdffonts で確かめられます。");
            return 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException or PlaywrightException or JsonException or IOException)
        {
            Console.Error.WriteLine($"見本の注文書を作れませんでした。{exception.Message}");
            if (exception is PlaywrightException)
            {
                Console.Error.WriteLine(
                    "ブラウザは、環境変数 CHROME_PATH に Chrome の場所が入っていればそれを、なければ Playwright の Chromium を使います。" +
                    "Playwright の Chromium は、ビルドのあとに pwsh tools/TonyaKit.SampleDocuments/bin/Debug/net10.0/playwright.ps1 install chromium で入れます。");
            }

            return 1;
        }
    }

    private static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>ソリューションのファイルがあるフォルダを、いまのフォルダから上へたどって探す。</summary>
    private static string? FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(Directory.GetCurrentDirectory()); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TonyaKit.slnx")))
            {
                return directory.FullName;
            }
        }

        return null;
    }
}
