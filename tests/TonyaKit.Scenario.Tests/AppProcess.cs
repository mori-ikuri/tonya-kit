using System.Diagnostics;
using System.Text;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// テストのために起こした、アプリ1つ分のプロセス。
/// ポートは、空いているものをアプリに選ばせ、起動の記録から読み取る。
/// </summary>
internal sealed class AppProcess : IAsyncDisposable
{
    private const string ListeningMarker = "Now listening on: ";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);

    private readonly Process _process;
    private readonly StringBuilder _log = new();
    private readonly TaskCompletionSource<string> _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private AppProcess(string name, Process process)
    {
        Name = name;
        _process = process;
    }

    public string Name { get; }

    /// <summary>アプリの場所(例:http://127.0.0.1:12345)。</summary>
    public string BaseUrl { get; private set; } = "";

    public string Log
    {
        get
        {
            lock (_log)
            {
                return _log.ToString();
            }
        }
    }

    /// <summary>
    /// アプリを起こし、つなげるようになるまで待つ。
    /// 開発と同じく http で動かす。環境変数(DBの接続先・時計のファイルなど)は、呼ぶ側が渡す。
    /// </summary>
    public static async Task<AppProcess> StartAsync(
        string name, string assemblyPath, IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = DotNet(assemblyPath);
        startInfo.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        var app = new AppProcess(name, new Process { StartInfo = startInfo, EnableRaisingEvents = true });
        app.Start();

        try
        {
            app.BaseUrl = await app._listening.Task.WaitAsync(StartTimeout);
            return app;
        }
        catch (Exception exception)
        {
            var log = app.Log;
            await app.DisposeAsync();
            throw new InvalidOperationException($"アプリ「{name}」が起きませんでした。記録:\n{log}", exception);
        }
    }

    /// <summary>
    /// 道具(DBの準備など)を1回走らせ、終わるまで待つ。道具が出した文(記録)を返す。
    /// 失敗したら(終了コードが0でない)、記録をつけて例外にする。
    /// </summary>
    public static async Task<string> RunToEndAsync(
        string name, string assemblyPath, IEnumerable<string> arguments, IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = DotNet(assemblyPath);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        await using var tool = new AppProcess(name, new Process { StartInfo = startInfo, EnableRaisingEvents = true });
        tool.Start();
        await tool._process.WaitForExitAsync().WaitAsync(StartTimeout);

        if (tool._process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"「{name}」が失敗しました(終了コード {tool._process.ExitCode})。記録:\n{tool.Log}");
        }

        return tool.Log;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or TimeoutException)
        {
            // もう終わっていたか、止まるのを待ちきれなかった。後片づけなので、テストの結果は変えない
        }
        finally
        {
            _process.Dispose();
        }
    }

    private static ProcessStartInfo DotNet(string assemblyPath)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            // 設定のファイル(appsettings.json)が、本体と同じ場所にある
            WorkingDirectory = Path.GetDirectoryName(assemblyPath),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(assemblyPath);
        return startInfo;
    }

    private void Start()
    {
        _process.OutputDataReceived += (_, e) => OnOutput(e.Data);
        _process.ErrorDataReceived += (_, e) => OnOutput(e.Data);
        _process.Exited += (_, _) =>
            _listening.TrySetException(new InvalidOperationException("つなげるようになる前に、プロセスが終わりました。"));

        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    private void OnOutput(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_log)
        {
            _log.AppendLine(line);
        }

        var index = line.IndexOf(ListeningMarker, StringComparison.Ordinal);
        if (index >= 0)
        {
            _listening.TrySetResult(line[(index + ListeningMarker.Length)..].Trim());
        }
    }
}
