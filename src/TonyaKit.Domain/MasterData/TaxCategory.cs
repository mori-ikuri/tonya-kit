namespace TonyaKit.Domain.MasterData;

/// <summary>税率の区分。期0では区分を持つだけで、消費税の計算はしない。</summary>
public enum TaxCategory
{
    /// <summary>標準(10%)。酒類・日用雑貨など。</summary>
    Standard = 1,

    /// <summary>軽減(8%)。飲食料品。</summary>
    Reduced = 2,
}
