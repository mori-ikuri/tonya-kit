using System.Diagnostics.CodeAnalysis;

namespace TonyaKit.Web.Shared;

/// <summary>
/// ログインのあとに戻る場所を、このアプリの中だけに限る。
/// 戻る場所はURLで渡されるので、そのまま信じると、よそのサイトへ送られてしまう(オープンリダイレクト)。
/// </summary>
public static class LocalUrl
{
    /// <summary>このアプリの中の場所なら、そのまま返す。ちがえば、最初のページを返す。</summary>
    public static string OrRoot(string? url) => IsLocal(url) ? url : "/";

    /// <summary>「/」で始まる、このアプリの中の場所か。</summary>
    public static bool IsLocal([NotNullWhen(true)] string? url)
    {
        if (string.IsNullOrEmpty(url) || url[0] != '/')
        {
            return false;
        }

        // 「//」と「/\」は、よそのサイトを指せるので通さない
        if (url.Length > 1 && (url[1] == '/' || url[1] == '\\'))
        {
            return false;
        }

        return !url.Any(char.IsControl);
    }
}
