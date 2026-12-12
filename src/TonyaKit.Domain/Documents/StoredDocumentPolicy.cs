using TonyaKit.Domain.Auth;

namespace TonyaKit.Domain.Documents;

/// <summary>
/// 保存した書類を、だれが・どの種類を差し替えられるか(docs/03-business.md の「電子取引データの保存」。期1-4)。
/// 差し替えは、経理と管理者だけ。自社がデータで渡した書類の写し(請求書・納品書)は、だれも差し替えない
/// (「発行した請求書は書き換えない」を、書類の側から崩さないため。直すときは、伝票を取り消して出し直す)。
/// 保存(取り込み)と、見る・探すは、事務のアプリに入れる役ならだれでもできる(ここでは決めない)。
/// ユースケースと画面の両方が、ここを見て確かめる。
/// </summary>
public static class StoredDocumentPolicy
{
    private static readonly IReadOnlyList<string> ReplacerRoles = [UserRole.Accounting, UserRole.Admin];

    /// <summary>この役の人が、書類を差し替えてよいか(役のどれか1つが、経理か管理者なら、よい)。</summary>
    public static bool MayReplace(IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        return roles.Any(role => ReplacerRoles.Contains(role, StringComparer.Ordinal));
    }

    /// <summary>この種類の書類を、差し替えられるか。受け取った書類は差し替えられ、自社の写し(請求書・納品書)は差し替えない。</summary>
    public static bool CanBeReplaced(StoredDocumentType documentType) => documentType switch
    {
        StoredDocumentType.OrderDocument or StoredDocumentType.SupplierInvoice => true,
        StoredDocumentType.Invoice or StoredDocumentType.DeliveryNote => false,

        // 種類を足したときに、差し替えられるかを決め忘れないように、知らない種類は例外にする
        _ => throw new ArgumentOutOfRangeException(nameof(documentType), documentType, "知らない書類の種類です。"),
    };
}
