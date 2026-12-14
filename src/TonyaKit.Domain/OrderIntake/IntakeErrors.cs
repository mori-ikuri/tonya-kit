namespace TonyaKit.Domain.OrderIntake;

/// <summary>注文書の取り込みの決まりに反したときの失敗。</summary>
public static class IntakeErrors
{
    public static readonly Error AlreadyConfirmed =
        new("order_intake.already_confirmed", "この注文書は、すでに確定しています(受注を作ってあります)。");

    public static readonly Error DocumentDateRequired =
        new("order_intake.document_date_required", "注文書の日付を入れてください。");

    public static readonly Error DraftLineNotFound =
        new("order_intake.draft_line_not_found", "明細が、下書きの行を指していません。画面を読み込み直してください。");
}
