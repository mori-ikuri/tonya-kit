using System.Diagnostics;
using Npgsql;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// テストのDBの表に、筋書きのテストがかけた鍵(<see cref="ScenarioFixture.LockTableAsync"/>)。
/// 別のつなぎのトランザクションで、いちばん強い鍵(ACCESS EXCLUSIVE)をかけておく。PostgreSQL では、ふつうの読み出し(SELECT)も、
/// この鍵が放されるまで待つ(行の鍵では待たないが、表のこの鍵では待つ)。
/// 捨てると(<see cref="DisposeAsync"/>。<c>await using</c> で使うので、途中で失敗しても必ず通る)、ロールバックして鍵を放す。
/// </summary>
public sealed class TableLock : IAsyncDisposable
{
    /// <summary>
    /// アプリの読み出しが鍵を待ち始めるまでの待ちの上限。アプリの読み出しの時間切れ(Npgsql の既定で30秒)より短くして、
    /// 待ち始めなかったときは、こちらの知らせで失敗させる。
    /// </summary>
    private static readonly TimeSpan BlockingTimeout = TimeSpan.FromSeconds(10);

    /// <summary>鍵を待っているつなぎを、見にいく間。</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    private readonly string _connectionString;
    private readonly string _table;
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    private TableLock(string connectionString, string table, NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connectionString = connectionString;
        _table = table;
        _connection = connection;
        _transaction = transaction;
    }

    /// <summary>表に鍵をかける(鍵がかかるまで待つ)。</summary>
    internal static async Task<TableLock> AcquireAsync(string connectionString, string table)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync();
            var transaction = await connection.BeginTransactionAsync();
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;

            // 表の名前は、筋書きのテストが書いた決まった名前だけ。念のため、名前として囲んで埋め込む
            command.CommandText = $"LOCK TABLE \"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\" IN ACCESS EXCLUSIVE MODE";
            await command.ExecuteNonQueryAsync();
            return new TableLock(connectionString, table, connection, transaction);
        }
        catch
        {
            // 鍵をかけられなかったら、つなぎを閉じる(トランザクションも終わる)
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// ほかのつなぎ(アプリの読み出し)が、この鍵を待ち始めるまで待つ(pg_stat_activity の、鍵を待っているつなぎのうち、
    /// この鍵に止められているもの)。上限までに待ち始めなければ、例外にする(読み出しがこの表を読まなくなったなど、
    /// 筋書きの前提が崩れたことを、時間しだいで通ったり落ちたりする形にせず、はっきり知らせるため)。
    /// </summary>
    public async Task WaitUntilBlockingAsync()
    {
        // 鍵をかけたつなぎとは別のつなぎで見る(pg_stat_activity の中身は、1つのトランザクションの間は、はじめに見たときのまま。
        // 鍵のトランザクションの中で見直しても、新しく待ち始めたつなぎが出てこない)
        await using var observer = new NpgsqlConnection(_connectionString);
        await observer.OpenAsync();
        await using var command = observer.CreateCommand();
        command.CommandText =
            "SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND @holder = ANY(pg_blocking_pids(pid))";
        command.Parameters.AddWithValue("holder", _connection.ProcessID);

        var stopwatch = Stopwatch.StartNew();
        while ((long)(await command.ExecuteScalarAsync() ?? 0L) == 0)
        {
            if (stopwatch.Elapsed > BlockingTimeout)
            {
                throw new TimeoutException($"アプリの読み出しが、表 {_table} の鍵を待ち始めませんでした({BlockingTimeout.TotalSeconds}秒)。");
            }

            await Task.Delay(PollInterval);
        }
    }

    /// <summary>ロールバックして、鍵を放す。</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _transaction.RollbackAsync();
        }
        finally
        {
            await _transaction.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
