namespace TonyaKit.Web.Shared;

/// <summary>
/// 会社の設定が変わったことを、同じ画面(ブラウザとのつながり)の中の部品に知らせる。
/// 「会社の設定」の画面で保存したときに、上の帯の会社名を読み直すために使う。
/// ほかの画面とほかのアプリは、次に画面を開いたときに、DBから読み直す。
/// </summary>
public sealed class CompanyProfileNotifier
{
    public event Func<Task>? Changed;

    public async Task NotifyChangedAsync()
    {
        if (Changed is { } changed)
        {
            await changed();
        }
    }
}
