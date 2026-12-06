namespace TonyaKit.Scenario.Tests;

/// <summary>ビルドされたアプリの本体が、どこにあるか。</summary>
internal static class RepositoryLayout
{
    private static readonly DirectoryInfo Output =
        new(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

    /// <summary>リポジトリのいちばん上のフォルダ。</summary>
    public static string Root { get; } = FindRoot();

    /// <summary>
    /// プロジェクトの本体(dll)の場所。
    /// このテストと同じ構成(Debug か Release)・同じ .NET の版でビルドされたものを指す。
    /// </summary>
    public static string AssemblyPath(string projectDirectory, string assemblyName)
    {
        // このテストの出力先は「…/bin/構成/.NETの版/」。3つのアプリも、同じ形に出る
        var targetFramework = Output.Name;
        var configuration = Output.Parent?.Name
            ?? throw new InvalidOperationException("テストの出力先の形が、思っていたものと違います。");

        var path = Path.Combine(Root, projectDirectory, "bin", configuration, targetFramework, assemblyName + ".dll");
        return File.Exists(path)
            ? path
            : throw new FileNotFoundException("アプリの本体が見つかりません。先にソリューションをビルドしてください。", path);
    }

    private static string FindRoot()
    {
        for (var directory = Output; directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TonyaKit.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("リポジトリの場所が分かりませんでした(TonyaKit.slnx が見つかりません)。");
    }
}
