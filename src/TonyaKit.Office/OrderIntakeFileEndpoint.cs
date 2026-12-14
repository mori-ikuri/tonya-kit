using TonyaKit.Application.OrderIntake;

namespace TonyaKit.Office;

/// <summary>
/// 取り込んだ注文書のファイル(原本)を開く口。事務のアプリを使える役の利用者だけが開ける(保存した書類の版のファイルを開く口と同じ)。
/// 取り込みの画面が、原本を画面の中(PDF は iframe、画像は img)に出すのに使う。
/// 開くたびに、ファイルの中身のハッシュ値を、取り込んだときの値と比べる(合わなければ、中身を返さない)。
/// 返し方(中身の種類・nosniff・no-store・ファイル名)は、<see cref="StoredFileResponse"/> と同じ。そのうえで、
/// 事務のアプリの画面の中には出せて、よそのサイトの画面の中には出させない CSP(frame-ancestors 'self')を付ける。
/// </summary>
internal static class OrderIntakeFileEndpoint
{
    /// <summary>原本を開く道(画面の iframe・img・リンクに使う。先頭の / は付けない)。</summary>
    public static string PathOf(Guid intakeId) => $"order-intake/{intakeId}/file";

    public static IEndpointRouteBuilder MapOrderIntakeFile(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/order-intake/{id:guid}/file", OpenAsync).RequireAuthorization();
        return endpoints;
    }

    private static async Task<IResult> OpenAsync(
        Guid id,
        OrderIntakeService intakes,
        HttpContext context,
        CancellationToken cancellationToken) =>
        StoredFileResponse.Of(await intakes.OpenFileAsync(id, cancellationToken), context, framed: true);
}
