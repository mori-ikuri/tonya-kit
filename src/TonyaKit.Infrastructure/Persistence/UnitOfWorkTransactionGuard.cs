using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>
/// 作業のまとまりの DbContext で、トランザクションの外で文が走ったら、その場で止める見張り。
/// 作業のまとまりは、はじめの読み出しで REPEATABLE READ のトランザクションを始め、どの表も同じ時点の中身で読む。
/// 新しい読み出しの口で、トランザクションを始め忘れると、その読み出しだけ時点がずれる。ふつうに動くので気づきにくい。
/// その忘れを、テストなどで、その口をはじめて通ったときに見つける。
/// 同じ印(<see cref="TonyaKitDbContext.RequiresTransaction"/>)を立てた読み出し(いくつもの文に分けて、同じ時点の中身で読む、
/// 請求書の詳細・出し直しで入る売上・入金の登録の画面・入金の詳しく・請求書の消込・ホーム)も、同じように見張る。
/// 印を立てていない DbContext(一覧などの読み出し・番号の採番)は、見ない。
/// </summary>
internal sealed class UnitOfWorkTransactionGuard : DbCommandInterceptor
{
    public static UnitOfWorkTransactionGuard Instance { get; } = new();

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        EnsureInTransaction(eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        EnsureInTransaction(eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        EnsureInTransaction(eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        EnsureInTransaction(eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        EnsureInTransaction(eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        EnsureInTransaction(eventData);
        return ValueTask.FromResult(result);
    }

    private static void EnsureInTransaction(CommandEventData eventData)
    {
        if (eventData.Context is TonyaKitDbContext { RequiresTransaction: true } db
            && db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "トランザクションが要る DbContext(作業のまとまり・同じ時点の中身で読む読み出し)の文が、トランザクションの外で走りました。"
                + "文を打つ前に、トランザクションを始めてください"
                + "(作業のまとまりの読み出しの口は、はじめに EfUnitOfWork の BeginIfNotStartedAsync を呼ぶ。"
                + "同じ時点の中身で読む読み出しは、InvoiceQueries の FindAsync・ListReissueSalesAsync のように、そのはじめで始める)。");
        }
    }
}
