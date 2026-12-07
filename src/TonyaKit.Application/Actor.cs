namespace TonyaKit.Application;

/// <summary>
/// 操作をする人(ログインしている利用者)。画面が、ログインの情報から作って、ユースケースに渡す。
/// 権限の確かめと、監査の記録の「だれが」に使う。
/// </summary>
/// <param name="UserId">利用者の Id。</param>
/// <param name="Name">記録に残す名前(画面に出す名前)。あとで名前が変わっても、記録はそのときの名前のまま。</param>
/// <param name="Roles">役(UserRole の値)。</param>
public sealed record Actor(Guid UserId, string Name, IReadOnlyCollection<string> Roles)
{
    public bool IsInRole(string role) => Roles.Contains(role, StringComparer.Ordinal);
}
