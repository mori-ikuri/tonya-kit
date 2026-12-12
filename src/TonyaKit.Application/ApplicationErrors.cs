using TonyaKit.Domain;

namespace TonyaKit.Application;

/// <summary>ユースケースが返す失敗。Domain の決まりではなく、「見つからない」「ぶつかった」などの失敗。</summary>
public static class ApplicationErrors
{
    public static readonly Error SalesOrderNotFound =
        new("sales_order.not_found", "受注が見つかりません。");

    public static readonly Error SaleNotFound =
        new("sale.not_found", "売上が見つかりません。");

    public static readonly Error InvoiceNotFound =
        new("invoice.not_found", "請求書が見つかりません。");

    public static readonly Error ShipmentNotFound =
        new("shipment.not_found", "出荷が見つかりません。");

    public static readonly Error CustomerNotFound =
        new("customer.not_found", "得意先が見つかりません。");

    public static readonly Error ShipToNotFound =
        new("ship_to.not_found", "納品先が見つかりません。");

    public static readonly Error ProductNotFound =
        new("product.not_found", "商品が見つかりません。");

    public static readonly Error WarehouseNotFound =
        new("warehouse.not_found", "倉庫がありません。先に倉庫を入れてください。");

    public static readonly Error LocationNotFound =
        new("location.not_found", "倉庫に棚がありません。先に棚を入れてください。");

    public static readonly Error Conflict =
        new("common.conflict", "ほかの人が先に更新しました。画面を読み込み直して、もう一度試してください。");

    public static readonly Error InvalidCredentials =
        new("auth.invalid_credentials", "利用者名かパスワードが違います。");

    public static readonly Error LockedOut =
        new("auth.locked_out", "まちがいが続いたので、しばらくログインできません。少し待ってから試してください。");

    public static readonly Error AppNotAllowed =
        new("auth.app_not_allowed", "この利用者は、このアプリを使えません。");

    public static readonly Error AdminOnly =
        new("auth.admin_only", "この操作は、管理者だけができます。");

    public static readonly Error StoredDocumentNotFound =
        new("stored_document.not_found", "保存した書類が見つかりません。");

    public static readonly Error OrderIntakeNotFound =
        new("order_intake.not_found", "注文書の取り込みが見つかりません。");

    public static readonly Error StoredFileMissing =
        new("stored_document.file_missing", "書類のファイルが、置き場所に見つかりません。管理者に知らせてください。");

    public static readonly Error StoredFileChanged =
        new("stored_document.file_changed", "書類のファイルが、保存したときと変わっています(ハッシュ値が合いません)。管理者に知らせてください。");

    public static readonly Error StoredDocumentReplaceNotAllowed =
        new("stored_document.replace_not_allowed", "差し替えは、経理と管理者だけができます。");

    public static readonly Error StoredDocumentSearchDateRangeReversed =
        new("stored_document.search_date_range_reversed", "取引の年月日の範囲は、始まりの日を、終わりの日より後にはできません。");

    public static readonly Error StoredDocumentSearchAmountRangeReversed =
        new("stored_document.search_amount_range_reversed", "金額の範囲は、下限を、上限より大きくはできません。");

    public static readonly Error StoredDocumentOwnCopyNotReplaceable =
        new(
            "stored_document.own_copy_not_replaceable",
            "自社の写し(請求書・納品書)は差し替えません。直すときは、伝票を取り消して出し直します。");

    public static readonly Error AuditLogSearchDateRangeReversed =
        new("audit_log.search_date_range_reversed", "期間は、始まりの日を、終わりの日より後にはできません。");
}
