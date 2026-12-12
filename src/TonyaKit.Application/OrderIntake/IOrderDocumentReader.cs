using TonyaKit.Domain.OrderIntake;

namespace TonyaKit.Application.OrderIntake;

/// <summary>
/// 読み取りの口:注文書のファイルを読んで、読み取りの結果(得意先と明細の候補・読めなかった所)を返す(docs/05-architecture.md の10)。
/// 差し替えられる。既定は、見本の読み取り役(Infrastructure。鍵なしで動く)。本物の読み取り役(AIのAPIを呼ぶ)は期4。
/// 読み取り役は、下書きの材料を返すだけで、確定しない(確定は、人が画面で行う)。
/// 読めないファイルでも、例外にせず、読めなかった所を返す。
/// </summary>
public interface IOrderDocumentReader
{
    /// <summary>読み取り役の名前(取り込みに残し、画面に出す)。</summary>
    string Name { get; }

    /// <summary>ファイルを読む。読めない所は、読めなかった所(人に見せる文)にして返す。</summary>
    Task<OrderDocumentReading> ReadAsync(OrderDocumentFile file, CancellationToken cancellationToken = default);
}

/// <summary>
/// 読み取り役に渡すファイル。ContentType は、中身の頭のバイトで決めた種類(PDF・PNG・JPEG)。
/// Sha256 は、中身の SHA-256(16進の小文字64文字)。
/// </summary>
public sealed record OrderDocumentFile(string FileName, string ContentType, byte[] Content, string Sha256);
