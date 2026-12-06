using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace TonyaKit.Integration.Tests;

/// <summary>テスト用の環境(手書きの見本)。開発の環境か、そうでないかを切り替える。</summary>
internal sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = environmentName;

    public string ApplicationName { get; set; } = "TonyaKit.Integration.Tests";

    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
