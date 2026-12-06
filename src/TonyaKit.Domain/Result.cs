using System.Diagnostics.CodeAnalysis;

namespace TonyaKit.Domain;

/// <summary>
/// 操作の結果。業務の決まりに反する操作は、例外ではなく、この型の失敗で返す。
/// 例外は、思いがけない失敗(プログラムのまちがいなど)だけに使う。
/// </summary>
public readonly struct Result
{
    private Result(Error? error) => Error = error;

    /// <summary>失敗の中身。成功のときは null。</summary>
    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    public static Result Success() => new(null);

    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(error);
    }

    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>値を返す操作の結果。成功なら値を、失敗なら失敗の中身を持つ。</summary>
public readonly struct Result<T>
{
    private readonly T? _value;

    private Result(T? value, Error? error)
    {
        _value = value;
        Error = error;
    }

    /// <summary>失敗の中身。成功のときは null。</summary>
    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    /// <summary>成功したときの値。失敗した結果から取ろうとすると例外になる。</summary>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"失敗した結果から値は取れません({Error.Code})。");

    public static Result<T> Success(T value) => new(value, null);

    public static Result<T> Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default, error);
    }

    public static implicit operator Result<T>(T value) => Success(value);

    public static implicit operator Result<T>(Error error) => Failure(error);
}
