namespace TonyaKit.Domain;

/// <summary>業務の決まりに反したときの、失敗の中身。</summary>
/// <param name="Code">プログラムが見分けるための短い名前(例:sales_order.no_lines)。</param>
/// <param name="Message">画面に出す、日本語の説明。</param>
public sealed record Error(string Code, string Message);
