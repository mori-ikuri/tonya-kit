namespace TonyaKit.Domain.Billing;

/// <summary>
/// 売掛の版(得意先ごとに1行)。その得意先の請求書の状態や残りを変える作業(入金の登録・請求書の取り消し・出し直し)は、
/// 同じ作業のまとまりの中で、この行を進める。同じ得意先で2つの作業が重なると、あとから保存したほうを、DBが断る(「ぶつかった」)。
/// 数そのものに意味は無い(進めて、行を書くことに意味がある)。読み出しの版(RowVersion)とも、保存した書類の版とも、別のもの。
/// </summary>
public sealed class ReceivableVersion
{
    // 保存の仕組みが読み出すときに使う
    private ReceivableVersion()
    {
    }

    public Guid CustomerId { get; private set; }

    /// <summary>進めた回数。まだ1回も進めていなければ 0。</summary>
    public long Revision { get; private set; }

    /// <summary>まだ行の無い得意先の、はじめの行(まだ1回も進めていない)。</summary>
    public static ReceivableVersion StartFor(Guid customerId) => new() { CustomerId = customerId };

    /// <summary>版を1つ進める。保存しなければ、進めたことにならない。</summary>
    public void Advance() => Revision++;
}
