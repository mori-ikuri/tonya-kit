using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// テストのしかけ:作業のまとまりが、保存の文を打ち終えて、コミットする直前に、ほかの操作を1回だけ割り込ませる。
/// 「先の作業が書いて、まだコミットしていないあいだに、あとの作業が保存する(あとの保存は、DBの中で、先のコミットを待つ)」時を、
/// 決まった順で作るために使う(<see cref="InterruptingUnitOfWorkFactory"/> の割り込みは、保存の文を打つ前まで)。
/// 何も頼まなければ、何もしない。
/// </summary>
internal sealed class CommitInterrupter : DbTransactionInterceptor
{
    private Func<Task>? _beforeCommit;

    /// <summary>
    /// 次に、どれかの作業のまとまりがコミットする直前(保存の文を打ち終えたあと)に、1回だけ <paramref name="interruption"/> を動かす。
    /// 割り込ませた操作の中で始めた作業のコミットには、もう割り込まない。
    /// 割り込ませた操作が戻るまで、コミットは進まない。このコミットを待つ作業(同じ行を書く作業)を割り込ませるときは、
    /// 走らせるだけにして、終わるのを待たずに戻る(終わるのを待つと、互いに待ち合って、どちらも進まない)。
    /// </summary>
    public void BeforeNextCommit(Func<Task> interruption) => _beforeCommit = interruption;

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        // 先に外してから動かす(割り込ませた操作の中で、もう一度割り込まないように)
        if (Interlocked.Exchange(ref _beforeCommit, null) is { } interruption)
        {
            await interruption();
        }

        return result;
    }

    // 待てない呼び出し(同期)のコミットの直前には、割り込ませられない
    public override InterceptionResult TransactionCommitting(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        if (Volatile.Read(ref _beforeCommit) is not null)
        {
            throw new NotSupportedException("同期のコミットの直前には、割り込ませられません。");
        }

        return result;
    }
}
