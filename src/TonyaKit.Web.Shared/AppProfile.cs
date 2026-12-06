using TonyaKit.Domain.Auth;

namespace TonyaKit.Web.Shared;

/// <summary>3つのアプリの、それぞれの顔(名前・色・クッキーの名前)。</summary>
public sealed record AppProfile(AppKind Kind, string AppName, string CssClass)
{
    public static AppProfile Office { get; } = new(AppKind.Office, "事務", "tk-app-office");

    public static AppProfile Warehouse { get; } = new(AppKind.Warehouse, "倉庫", "tk-app-warehouse");

    public static AppProfile Portal { get; } = new(AppKind.Portal, "取引先の窓口", "tk-app-portal");

    // localhost では、ポートが違ってもクッキーが混ざる。名前をアプリごとに変えて、混ざらないようにする。

    /// <summary>ログインのクッキーの名前。</summary>
    public string SignInCookieName => $".TonyaKit.{Kind}";

    /// <summary>フォームのしるし(偽の送信を防ぐトークン)のクッキーの名前。</summary>
    public string AntiforgeryCookieName => $".TonyaKit.{Kind}.Antiforgery";
}
