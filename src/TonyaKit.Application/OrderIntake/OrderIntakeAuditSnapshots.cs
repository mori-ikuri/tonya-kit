using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.OrderIntake;

namespace TonyaKit.Application.OrderIntake;

/// <summary>
/// 監査の記録に残す、注文書の取り込みの中身。取り込み(作成)では、ファイルの情報と、見せた下書き。
/// 確定では、作った受注・原本を入れた保存した書類・直した所も入る。読み取りの結果は、取り込みの行に残る。
/// </summary>
internal sealed record OrderIntakeSnapshot(
    OrderDocumentIntakeStatus Status,
    string FileName,
    string ContentType,
    string Sha256,
    long Size,
    string ReaderName,
    IntakeDraft Draft,
    Guid? SalesOrderId,
    Guid? StoredDocumentId,
    IReadOnlyList<IntakeAmendment>? Amendments)
{
    public static OrderIntakeSnapshot Of(OrderDocumentIntake intake) => new(
        intake.Status,
        intake.FileName,
        intake.ContentType,
        intake.Sha256,
        intake.Size,
        intake.ReaderName,
        intake.Draft,
        intake.SalesOrderId,
        intake.StoredDocumentId,
        intake.Amendments);
}

/// <summary>監査の記録に残す、呼び名の表の1行(得意先・そろえた書き方・商品)。</summary>
internal sealed record CustomerProductAliasSnapshot(Guid CustomerId, string WrittenName, Guid ProductId)
{
    public static CustomerProductAliasSnapshot Of(CustomerProductAlias alias) =>
        new(alias.CustomerId, alias.WrittenName, alias.ProductId);
}
