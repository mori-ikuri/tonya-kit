namespace TonyaKit.Domain.Billing;

/// <summary>
/// 請求書の番号の行(1行だけ持つ)。請求書の番号は欠番を作らないので、DBのシーケンスではなく、この行を、
/// 発行と同じ作業のまとまりで進める(docs/05 §7)。発行が通らなければ、番号も進まない。
/// 同じ時に2人が進めようとすると、あとの人は「ぶつかった」になる。
/// </summary>
public sealed class InvoiceNumberCounter
{
    /// <summary>番号の行の Id(1行だけなので、決まった値)。</summary>
    public const int SingletonId = 1;

    // 保存の仕組みが読み出すときに使う
    private InvoiceNumberCounter()
    {
    }

    public int Id { get; private set; }

    /// <summary>これまでに採った、いちばん大きい連番。まだ1つも採っていなければ 0。</summary>
    public long LastSerial { get; private set; }

    /// <summary>連番を1つ進めて、その連番を返す。保存しなければ、進めたことにならない。</summary>
    public long Next() => ++LastSerial;
}
