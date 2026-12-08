namespace TonyaKit.Web.Shared;

/// <summary>3つのアプリに共通の場所(パス)。</summary>
public static class AppRoutes
{
    public const string Login = "/login";

    public const string Logout = "/logout";

    /// <summary>ログインしているが、開こうとした画面を開ける役ではないときに、送る場所。</summary>
    public const string AccessDenied = "/access-denied";
}
