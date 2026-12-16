using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.OrderIntake;

/// <summary>
/// 取り込む注文書のファイル(画面で選んだもの)。中身の種類は渡さない(中身の頭のバイトで決める。呼ぶ側の言う種類は信じない)。
/// </summary>
public sealed record OrderDocumentUpload(string FileName, ReadOnlyMemory<byte> Content);

/// <summary>取り込みが通ったあとに返すもの。Version は、取り込みの版(この下書きで確定するときに渡す)。</summary>
public sealed record OrderIntakeSaved(Guid Id, RowVersion Version);

/// <summary>
/// 取り込みの一覧の1行。得意先は、確定したものは受注の得意先、まだのものは下書きの得意先の候補(無ければ null)。
/// 受注は、確定したものだけにある。
/// </summary>
public sealed record OrderIntakeSummary(
    Guid Id,
    DateTimeOffset ReadAt,
    string FileName,
    OrderDocumentIntakeStatus Status,
    string? CustomerName,
    Guid? SalesOrderId,
    string? SalesOrderNumber);

/// <summary>
/// 取り込み1件の中身。下書き(見せるもの)・読み取り役の名前・取り込んだ人と時刻。
/// 確定したあとは、確定した人と時刻・作った受注・原本を入れた保存した書類・直した所(確定の前は空の並び)も持つ。
/// Version は、読み出したときの版。この下書きで確定するときに、そのまま渡す。
/// 単価は持たない。受注の画面と同じく、得意先を選んだときに、マスタの読み出し(得意先ごとの単価か、標準の単価)で出す。
/// </summary>
public sealed record OrderIntakeDetail(
    Guid Id,
    OrderDocumentIntakeStatus Status,
    string FileName,
    string ContentType,
    string Sha256,
    long Size,
    string ReaderName,
    IntakeDraft Draft,
    string ReadByName,
    DateTimeOffset ReadAt,
    string? ConfirmedByName,
    DateTimeOffset? ConfirmedAt,
    Guid? SalesOrderId,
    string? SalesOrderNumber,
    Guid? StoredDocumentId,
    IReadOnlyList<IntakeAmendment> Amendments,
    RowVersion Version);

/// <summary>
/// 確定するときの入力(人が原本を見ながら確かめた中身)。Version は、取り込みの画面を開いたときの版。
/// 納品先は、その得意先のものを選ぶ(確定には要る)。希望の納期は、無くてもよい。
/// 単価は渡さない(受注の画面と同じく、得意先ごとの単価があればそれ、なければ商品の標準の単価)。
/// </summary>
public sealed record OrderIntakeConfirmation(
    Guid IntakeId,
    RowVersion Version,
    Guid CustomerId,
    Guid? ShipToId,
    DateOnly DocumentDate,
    DateOnly? RequestedDeliveryDate,
    IReadOnlyList<OrderIntakeConfirmationLine> Lines);

/// <summary>
/// 確定する明細の1行。DraftLineNumber は、下書きのどの行から来たか(手で足した行は null)。
/// 数量は、Unit で選んだ単位(バラかケース)の数。
/// CandidateProductId は、画面が、その行に見せていた商品の候補(確定する得意先で出したもの。
/// <see cref="OrderIntakeService.ListCandidateLinesAsync"/>。下書きの得意先のままなら、下書きの候補)。
/// 候補が無かった行と、手で足した行は null。確定は、これを、確定する得意先でいま出した候補と比べ、
/// 違えば(画面が候補を出したあとに、呼び名の表が変わっていたら)、何も変えずに「ぶつかった」を返す。
/// </summary>
public sealed record OrderIntakeConfirmationLine(
    int? DraftLineNumber, Guid ProductId, int Quantity, QuantityUnit Unit, Guid? CandidateProductId);

/// <summary>確定が通ったあとに返すもの:作った受注(Id と番号)・原本を入れた保存した書類・直した所。</summary>
public sealed record OrderIntakeConfirmed(
    Guid IntakeId,
    Guid SalesOrderId,
    string SalesOrderNumber,
    Guid StoredDocumentId,
    IReadOnlyList<IntakeAmendment> Amendments);
