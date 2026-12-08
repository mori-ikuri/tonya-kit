using Npgsql;
using TonyaKit.Infrastructure;

namespace TonyaKit.Tests.Shared;

/// <summary>
/// テストのたびに使い捨てる、本物のPostgreSQLのDB。名前を毎回変え、終わったら消す。
/// 接続先は、環境変数 TONYAKIT_TEST_PG で渡す(DBを作れる利用者のもの)。なければ、開発用の既定の値を使う。
/// DBそのものは、DBの準備(マイグレーション)が作る。ここでは、名前を決めることと、消すことだけを受け持つ。
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    public const string EnvironmentVariable = "TONYAKIT_TEST_PG";

    // DBを消すのを、やり直す回数と間
    private const int MaxDropAttempts = 10;
    private static readonly TimeSpan DropRetryDelay = TimeSpan.FromMilliseconds(500);

    private readonly string _adminConnectionString;

    public TestDatabase()
    {
        var server = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(server))
        {
            server = DevelopmentDefaults.ConnectionString;
        }

        Name = $"tonyakit_test_{Guid.NewGuid():N}";
        ConnectionString = new NpgsqlConnectionStringBuilder(server) { Database = Name }.ConnectionString;
        _adminConnectionString =
            new NpgsqlConnectionStringBuilder(server) { Database = "postgres", Pooling = false }.ConnectionString;
    }

    public string Name { get; }

    public string ConnectionString { get; }

    /// <summary>
    /// DBを消す。つないだままの接続が残っていても、切って消す。
    /// PostgreSQL の自動の掃除(autovacuum)が、ちょうどそのDBで動いていると、管理者(superuser)でない利用者は、
    /// その接続を切れずに失敗する(42501)。掃除はすぐに終わるので、少し待って、やり直す(合わせて5秒まで)。
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await DropAsync();
                return;
            }
            catch (PostgresException exception)
                when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege && attempt < MaxDropAttempts)
            {
                await Task.Delay(DropRetryDelay);
            }
        }
    }

    private async Task DropAsync()
    {
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();

        // 名前は、上で作った決まった形(英数字と下線)だけなので、そのまま埋め込んでよい
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)";
        await command.ExecuteNonQueryAsync();
    }
}
