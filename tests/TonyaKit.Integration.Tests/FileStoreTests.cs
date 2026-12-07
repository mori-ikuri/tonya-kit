using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TonyaKit.Application.Documents;
using TonyaKit.Infrastructure;
using TonyaKit.Infrastructure.Files;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 書類のファイルの置き場所(docs/phase-1.md 1-1 の手順6)。既定は手元のフォルダで、場所は構成で渡す。
/// 開発の既定の場所は、git に入らない場所(リポジトリの外)にする。
/// </summary>
public sealed class FileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"tonyakit-files-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact(DisplayName = "中身の SHA-256 を名前にして置き、同じ中身で読める。フォルダは、初めて置くときに作る")]
    public async Task Saves_by_hash_and_reads_back()
    {
        var store = new LocalFileStore(_root);
        var content = Encoding.UTF8.GetBytes("見本の中身");
        var key = Sha256Hex(content);
        Assert.False(Directory.Exists(_root));

        await store.SaveAsync(key, content);

        Assert.Equal(Path.Combine(_root, key[..2], key), Assert.Single(Files()));
        Assert.Equal(content, await store.ReadAsync(key));
    }

    [Fact(DisplayName = "同じキーで2回置いても、ファイルは1つで、先に置いた中身を書き換えない")]
    public async Task Saving_the_same_key_twice_does_not_overwrite()
    {
        var store = new LocalFileStore(_root);
        var content = Encoding.UTF8.GetBytes("先に置いた中身");
        var key = Sha256Hex(content);
        await store.SaveAsync(key, content);

        await store.SaveAsync(key, Encoding.UTF8.GetBytes("あとから来た、ちがう中身"));

        Assert.Single(Files());
        Assert.Equal(content, await store.ReadAsync(key));
    }

    [Fact(DisplayName = "置いていないキーは、null を返す")]
    public async Task Missing_key_reads_as_null()
    {
        var store = new LocalFileStore(_root);

        Assert.Null(await store.ReadAsync(new string('0', 64)));
    }

    [Theory(DisplayName = "キーが SHA-256 の16進(小文字64文字)でなければ断る(置き場所の外を指させない)")]
    [InlineData("")]
    [InlineData("../../outside")]
    [InlineData("..")]
    [InlineData("ABCDEF0000000000000000000000000000000000000000000000000000000000")]
    [InlineData("000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("00000000000000000000000000000000000000000000000000000000000000/0")]
    public async Task Malformed_key_is_rejected(string key)
    {
        var store = new LocalFileStore(_root);

        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(key, new byte[] { 1 }));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReadAsync(key));
        Assert.False(Directory.Exists(_root));
    }

    [Fact(DisplayName = "構成の FileStore:Root があれば、その場所に置く(開発の環境のほかでも)")]
    public void Configured_root_is_used()
    {
        Assert.Equal(_root, ResolveRoot("Development", _root));
        Assert.Equal(_root, ResolveRoot("Production", _root));
    }

    [Fact(DisplayName = "開発の環境で構成が無ければ、リポジトリの外の、利用者ごとのアプリのデータの場所に置く(git に入らない)")]
    public void Development_default_is_outside_the_repository()
    {
        var root = ResolveRoot("Development", root: null);

        var localData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        Assert.Equal(Path.Combine(localData, "TonyaKit", "files"), root);
        Assert.True(Path.IsPathFullyQualified(root));

        // テストは、リポジトリの中(bin の下)で動いている。その木の外にあること
        var repository = FindRepositoryRoot();
        Assert.False(
            root.StartsWith(repository + Path.DirectorySeparatorChar, StringComparison.Ordinal),
            $"既定の置き場所({root})が、リポジトリ({repository})の中にあります。");
    }

    [Theory(DisplayName = "開発の環境のほかでは、構成が無いと、起動のときに止める")]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Other_environments_require_the_setting(string environmentName)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => ResolveRoot(environmentName, root: null));

        Assert.Contains("FileStore:Root", exception.Message);
    }

    private static string ResolveRoot(string environmentName, string? root)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [FileStoreSettings.ConfigurationKey] = root })
            .Build();

        var services = new ServiceCollection();
        services.AddTonyaKitFileStore(configuration, new FakeHostEnvironment(environmentName));

        using var provider = services.BuildServiceProvider();
        return Assert.IsType<LocalFileStore>(provider.GetRequiredService<IFileStore>()).Root;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TonyaKit.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("リポジトリのいちばん上が見つかりません。");
    }

    private static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    private List<string> Files() =>
        Directory.Exists(_root) ? Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).ToList() : [];
}
