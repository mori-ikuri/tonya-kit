namespace TonyaKit.Domain.Audit;

/// <summary>監査の記録の操作(何をした)。記録する場面を足すときに、ここも足す。</summary>
public enum AuditAction
{
    /// <summary>作成(初めて作った)。</summary>
    Create = 1,

    /// <summary>変更。</summary>
    Update = 2,

    /// <summary>確定。</summary>
    Confirm = 3,

    /// <summary>保存(書類を初めて保存した)。</summary>
    Store = 4,

    /// <summary>差し替え(書類の新しい版を足した)。</summary>
    Replace = 5,

    /// <summary>取消(確定した伝票を、取り消した)。</summary>
    Cancel = 6,

    /// <summary>返品(元の売上を指して、マイナスの売上を立てた)。</summary>
    Return = 7,

    /// <summary>赤黒(元の売上を、取り消しの伝票と正しい伝票で直した)。</summary>
    Reverse = 8,

    /// <summary>発行(請求書を出した)。</summary>
    Issue = 9,
}
