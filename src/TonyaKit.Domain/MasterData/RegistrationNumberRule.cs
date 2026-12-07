namespace TonyaKit.Domain.MasterData;

/// <summary>
/// 登録番号(適格請求書発行事業者の番号)の決まり。形だけを確かめる:T のあとに、数字(半角の0〜9)が13桁。
/// 検査用の数字は確かめない(見本の番号は、実在の番号と重ならないように、わざと合わない形にしているため。docs/02)。
/// </summary>
public static class RegistrationNumberRule
{
    public const int Length = 14;

    public static bool IsValid(string? registrationNumber) =>
        registrationNumber is { Length: Length }
        && registrationNumber[0] == 'T'
        && registrationNumber.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0;
}
