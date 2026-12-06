using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace TonyaKit.DevTools;

/// <summary>
/// 3つのアプリを、1つの命令で起こす。Windows でも Linux でも同じ命令で動くように、シェルの台本にはしていない。
/// それぞれを「dotnet run」で起こすので、ポートと環境は、各アプリの Properties/launchSettings.json のとおりになる。
/// </summary>
internal static class StartCommand
{
    private static readonly (string Label, string Project)[] Apps =
    [
        ("事務", "src/TonyaKit.Office"),
        ("倉庫", "src/TonyaKit.Warehouse"),
        ("窓口", "src/TonyaKit.Portal"),
    ];

    public static async Task<int> RunAsync()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Console.Error.WriteLine("リポジトリの場所が分かりませんでした(TonyaKit.slnx が見つかりません)。");
            return 1;
        }

        Console.WriteLine("3つのアプリを起こします。止めるときは Ctrl+C を押してください。");

        // Ctrl+C(と、止める合図)を受けたら、すぐには落ちずに、下で3つのアプリを止めてから終わる
        using var stopping = new CancellationTokenSource();
        void OnStopSignal(PosixSignalContext context)
        {
            context.Cancel = true;
            stopping.Cancel();
        }

        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnStopSignal);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnStopSignal);

        var processes = Apps.Select(app => Start(root, app.Label, app.Project)).ToList();
        try
        {
            // どれか1つでも終わったら(ポートがふさがっている、など)、全部を止める
            var exits = processes.Select(process => process.WaitForExitAsync(stopping.Token)).ToList();
            await Task.WhenAny(exits);

            // Ctrl+C は、アプリの側にも同時に届く。アプリが先に終わっても「止めた」と分かるように、少しだけ待って確かめる
            if (!stopping.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300));
            }

            if (stopping.IsCancellationRequested)
            {
                Console.WriteLine("3つのアプリを止めます。");
                return 0;
            }

            Console.Error.WriteLine("アプリが終わったので、ほかのアプリも止めます。上の記録を見てください。");
            return 1;
        }
        finally
        {
            foreach (var process in processes)
            {
                Stop(process);
            }
        }
    }

    private static Process Start(string root, string label, string project)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        // この道具をビルドしたときに、3つのアプリも同じ構成でビルドされている(csproj の参照)。もう一度はビルドしない
        foreach (var argument in new[] { "run", "--no-build", "--configuration", BuildConfiguration, "--project", project })
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) => Relay(Console.Out, label, e.Data);
        process.ErrorDataReceived += (_, e) => Relay(Console.Error, label, e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static void Relay(TextWriter writer, string label, string? line)
    {
        if (line is not null)
        {
            writer.WriteLine($"[{label}] {line}");
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                // 「dotnet run」の下で動いているアプリごと止める
                process.Kill(entireProcessTree: true);
                process.WaitForExit(TimeSpan.FromSeconds(10));
            }
        }
        catch (InvalidOperationException)
        {
            // もう終わっていた
        }
        finally
        {
            process.Dispose();
        }
    }

    /// <summary>この道具がビルドされた構成(Debug か Release)。3つのアプリも、同じ構成のものを起こす。</summary>
    private static string BuildConfiguration =>
        typeof(StartCommand).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";

    /// <summary>ソリューションのファイルがあるフォルダを、上へたどって探す。</summary>
    private static string? FindRepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TonyaKit.slnx")))
                {
                    return directory.FullName;
                }
            }
        }

        return null;
    }
}
