using System.Text.Json;
using Microsoft.Playwright;

namespace TonyaKit.SampleDocuments;

/// <summary>ブラウザで作った見本の注文書(PDF と、同じ中身の画像)。</summary>
internal sealed record RenderedDocument(byte[] Pdf, byte[] Png);

/// <summary>
/// 注文書の HTML を、ブラウザ(Playwright)で PDF と PNG にする。
/// ブラウザは、筋書きのテストと同じく、環境変数 CHROME_PATH があればその Chrome、なければ Playwright の Chromium を使う。
/// HTML は、ファイルの場所から開かずに、ページに直に入れる(PDF の題などに、手元のパスが入らないようにするため)。
/// </summary>
internal static class OrderDocumentRenderer
{
    /// <summary>字体の PostScript の名前。この字体(Noto Sans JP の Regular)のほかで描いた字があれば、作らない。</summary>
    public const string FontPostScriptName = "NotoSansJP-Regular";

    // 紙(A4)の大きさを、画面の px にしたもの(1mm は 96 / 25.4 px。210mm は 793.7px、297mm は 1122.5px)。画面は、端数を切り上げる
    private const double PageHeightPx = 297 * 96 / 25.4;

    private const int ViewportWidth = 794;

    private const int ViewportHeight = 1123;

    // 画像は、画面の px の2倍の細かさにする(A4 で 1588 × 2246 ピクセル。およそ 192 dpi で、ファクスや読み取り機の画像に近い)
    private const float ImageScale = 2;

    // PDF の作り手(Creator)の欄。ブラウザは、ここにブラウザの User-Agent(ブラウザの名前と版と OS)を入れるので、
    // この道具の名前にする(作った機械の OS やブラウザを、PDF に残さないため)
    private const string Creator = "TonyaKit.SampleDocuments";

    public static async Task<RenderedDocument> RenderAsync(string html)
    {
        using var playwright = await Playwright.CreateAsync();
        var chromePath = Environment.GetEnvironmentVariable("CHROME_PATH");
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            ExecutablePath = string.IsNullOrWhiteSpace(chromePath) ? null : chromePath,
            Args = [$"--user-agent={Creator}"],
        });

        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = ViewportWidth, Height = ViewportHeight },
            DeviceScaleFactor = ImageScale,
        });
        await page.SetContentAsync(html);

        await WaitForFontAsync(page);
        await CheckRenderedFontsAsync(page);
        await CheckFitsOnePageAsync(page);

        // 画像は、紙と同じ大きさの画面の写し。PDF は、紙の大きさと余白を、HTML の @page のとおりにする
        var png = await page.ScreenshotAsync(new PageScreenshotOptions { Type = ScreenshotType.Png });
        var pdf = await page.PdfAsync(new PagePdfOptions { PreferCSSPageSize = true, PrintBackground = true });
        return new RenderedDocument(pdf, png);
    }

    /// <summary>@font-face の字体(渡された字体のファイル)を読み終えるまで待つ。読めない字体のファイルなら、作らない。</summary>
    private static async Task WaitForFontAsync(IPage page)
    {
        var statuses = await page.EvaluateAsync<string[]>(
            """
            async () => {
              const faces = [...document.fonts];
              await Promise.allSettled(faces.map(face => face.load()));
              return faces.map(face => face.status);
            }
            """);
        if (statuses is not ["loaded"])
        {
            throw new InvalidOperationException(
                $"渡された字体のファイルを、ブラウザが読めませんでした(字体の状態:{string.Join("、", statuses)})。" +
                "Noto Sans JP の Regular の OTF のファイルを渡してください。");
        }
    }

    /// <summary>
    /// ページの字を描いた字体が、渡された字体(Noto Sans JP の Regular)だけであることを、ブラウザ(DevTools の口)に確かめる。
    /// 字体に無い字があると、ブラウザは手元の別の字体で描き、PDF にもその字体が埋め込まれるので、作らずに止める。
    /// </summary>
    private static async Task CheckRenderedFontsAsync(IPage page)
    {
        var session = await page.Context.NewCDPSessionAsync(page);
        await session.SendAsync("DOM.enable");
        await session.SendAsync("CSS.enable");
        var document = await session.SendAsync("DOM.getDocument");
        var rootNodeId = document!.Value.GetProperty("root").GetProperty("nodeId").GetInt32();
        var nodes = await session.SendAsync(
            "DOM.querySelectorAll", new Dictionary<string, object> { ["nodeId"] = rootNodeId, ["selector"] = "body, body *" });

        var fonts = new SortedSet<string>(StringComparer.Ordinal);
        var glyphCount = 0;
        foreach (var nodeId in nodes!.Value.GetProperty("nodeIds").EnumerateArray())
        {
            var usage = await session.SendAsync(
                "CSS.getPlatformFontsForNode", new Dictionary<string, object> { ["nodeId"] = nodeId.GetInt32() });
            foreach (var font in usage!.Value.GetProperty("fonts").EnumerateArray())
            {
                fonts.Add(Describe(font));
                glyphCount += font.GetProperty("glyphCount").GetInt32();
            }
        }

        if (glyphCount == 0 || fonts.Count != 1 || fonts.Min != Describe(FontPostScriptName, isCustomFont: true))
        {
            throw new InvalidOperationException(
                $"注文書の字を、渡された字体({FontPostScriptName})のほかの字体でも描いています(描いた字体:{string.Join("、", fonts)})。" +
                "Noto Sans JP の Regular を渡しているか、字体に無い字を使っていないかを確かめてください。");
        }
    }

    /// <summary>描いた字体を、PostScript の名前(無ければ、字体の名前)と、渡された字体か手元の字体かで表す。</summary>
    private static string Describe(JsonElement font)
    {
        var name = font.TryGetProperty("postScriptName", out var postScriptName) ? postScriptName.GetString() : null;
        if (string.IsNullOrEmpty(name))
        {
            name = font.GetProperty("familyName").GetString() ?? "";
        }

        return Describe(name, font.GetProperty("isCustomFont").GetBoolean());
    }

    private static string Describe(string name, bool isCustomFont) => isCustomFont ? $"{name}(渡された字体)" : $"{name}(手元の字体)";

    /// <summary>注文書が、紙(A4)1枚に収まることを確かめる(はみ出すと、PDF が2ページになり、画像では切れるため)。</summary>
    private static async Task CheckFitsOnePageAsync(IPage page)
    {
        var bottom = await page.EvaluateAsync<double>("() => document.body.getBoundingClientRect().bottom");
        if (bottom > PageHeightPx)
        {
            throw new InvalidOperationException($"注文書が、紙(A4)1枚に収まりません(下の端:{bottom:0.#}px。紙の高さ:{PageHeightPx:0.#}px)。");
        }
    }
}
