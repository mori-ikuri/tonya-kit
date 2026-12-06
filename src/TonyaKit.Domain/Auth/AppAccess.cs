namespace TonyaKit.Domain.Auth;

/// <summary>
/// どの役が、どのアプリを使えるか。
/// 事務・経理・営業・管理者は事務のアプリ、倉庫は倉庫のアプリ、取引先は窓口。
/// </summary>
public static class AppAccess
{
    private static readonly IReadOnlyList<string> OfficeRoles =
        [UserRole.Office, UserRole.Accounting, UserRole.Sales, UserRole.Admin];

    private static readonly IReadOnlyList<string> WarehouseRoles = [UserRole.Warehouse];

    private static readonly IReadOnlyList<string> PortalRoles = [UserRole.Partner];

    public static IReadOnlyList<string> RolesFor(AppKind app) => app switch
    {
        AppKind.Office => OfficeRoles,
        AppKind.Warehouse => WarehouseRoles,
        AppKind.Portal => PortalRoles,
        _ => throw new ArgumentOutOfRangeException(nameof(app), app, "知らないアプリの種類です。"),
    };

    public static bool CanUse(AppKind app, IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var allowed = RolesFor(app);
        return roles.Any(role => allowed.Contains(role, StringComparer.Ordinal));
    }
}
