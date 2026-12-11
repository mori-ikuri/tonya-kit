using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// テストのしかけ:アプリがDBに打った文を記録する。文と文のあいだに、ほかの操作を1回だけ割り込ませることもできる。
/// 「いくつもの文に分けて読んでいるか」「分けて読んでも、同じ時点の中身で読んでいるか」を、DBに打った文そのもので確かめるために使う。
/// 何も頼まなければ、何もしない。
/// </summary>
internal sealed class SqlRecorder : DbCommandInterceptor
{
    private readonly Lock _gate = new();
    private readonly List<RecordedStatement> _statements = [];
    private bool _recording;
    private Guid? _contextId;
    private int _interruptBefore;
    private Func<Task>? _interruption;

    /// <summary>
    /// 次の記録で、<paramref name="number"/> 番めの文を打つ直前に、1回だけ <paramref name="interruption"/> を動かす。
    /// 割り込ませた操作は、別の DbContext で、保存まで終える(その文は、記録に入らない)。
    /// </summary>
    public void BeforeStatement(int number, Func<Task> interruption)
    {
        lock (_gate)
        {
            _interruptBefore = number;
            _interruption = interruption;
        }
    }

    /// <summary>
    /// <paramref name="operation"/> を動かして、その結果と、そのあいだにDBに打った文を返す。
    /// 記録するのは、はじめに文を打った DbContext(1つの読み出し・1つの作業のまとまり)の文だけ。
    /// </summary>
    public async Task<(T Result, IReadOnlyList<RecordedStatement> Statements)> RecordAsync<T>(Func<Task<T>> operation)
    {
        lock (_gate)
        {
            _statements.Clear();
            _contextId = null;
            _recording = true;
        }

        try
        {
            var result = await operation();
            lock (_gate)
            {
                return (result, _statements.ToList());
            }
        }
        finally
        {
            // 動かなかった割り込みは、次の記録に持ち越さない
            lock (_gate)
            {
                _recording = false;
                _interruptBefore = 0;
                _interruption = null;
            }
        }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Intercept(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await InterceptAsync(command, eventData);
        return result;
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Intercept(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        await InterceptAsync(command, eventData);
        return result;
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Intercept(command, eventData);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await InterceptAsync(command, eventData);
        return result;
    }

    private async ValueTask InterceptAsync(DbCommand command, CommandEventData eventData)
    {
        if (Add(command, eventData) is { } interruption)
        {
            await interruption();
        }
    }

    // 待てない呼び出し(同期)の文の直前には、割り込ませられない
    private void Intercept(DbCommand command, CommandEventData eventData)
    {
        if (Add(command, eventData) is not null)
        {
            throw new NotSupportedException("同期の文の直前には、割り込ませられません。");
        }
    }

    /// <summary>
    /// 文を記録に足す。その文の直前に割り込ませる操作があれば、外してから返す(割り込ませた操作の中で、もう一度割り込まないように)。
    /// </summary>
    private Func<Task>? Add(DbCommand command, CommandEventData eventData)
    {
        lock (_gate)
        {
            if (!_recording || eventData.Context is not { } context)
            {
                return null;
            }

            _contextId ??= context.ContextId.InstanceId;
            if (context.ContextId.InstanceId != _contextId)
            {
                return null;
            }

            // 値は、あとで同じ文をもう一度打てるように、写しを取っておく
            var parameters = command.Parameters.Cast<ICloneable>().Select(parameter => (DbParameter)parameter.Clone()).ToList();
            _statements.Add(new RecordedStatement(
                command.CommandText,
                parameters,
                command.Transaction?.IsolationLevel,
                context is TonyaKitDbContext { RequiresTransaction: true }));
            if (_statements.Count != _interruptBefore)
            {
                return null;
            }

            var interruption = _interruption;
            _interruption = null;
            return interruption;
        }
    }
}

/// <summary>
/// 記録した文。IsolationLevel は、その文が走ったトランザクションの分離の水準(トランザクションの外なら null)。
/// Watched は、その文を打った DbContext が、見張り(トランザクションの外で文が走ったら、その場で止める)の対象だったか。
/// </summary>
internal sealed record RecordedStatement(string Sql, IReadOnlyList<DbParameter> Parameters, IsolationLevel? IsolationLevel, bool Watched);
