namespace TonyaKit.Domain.Tests;

/// <summary>結果の型(Result)のふるまい。</summary>
public class ResultTests
{
    private static readonly Error SampleError = new("sample.error", "見本の失敗です。");

    [Fact(DisplayName = "成功の結果は、失敗の中身を持たない")]
    public void Success_HasNoError()
    {
        var result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Null(result.Error);
    }

    [Fact(DisplayName = "失敗の結果は、失敗の中身を持つ")]
    public void Failure_HasError()
    {
        Result result = SampleError;

        Assert.True(result.IsFailure);
        Assert.False(result.IsSuccess);
        Assert.Equal(SampleError, result.Error);
    }

    [Fact(DisplayName = "値つきの成功からは、値を取れる")]
    public void SuccessOfT_HasValue()
    {
        Result<int> result = 42;

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
    }

    [Fact(DisplayName = "値つきの失敗から値を取ろうとすると、例外になる")]
    public void FailureOfT_ValueThrows()
    {
        Result<int> result = SampleError;

        Assert.True(result.IsFailure);
        Assert.Equal(SampleError, result.Error);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }
}
