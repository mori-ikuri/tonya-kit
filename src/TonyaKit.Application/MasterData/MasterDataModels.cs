using TonyaKit.Domain;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Application.MasterData;

/// <summary>得意先を選ぶときの1件。</summary>
public sealed record CustomerOption(Guid Id, string Code, string Name);

/// <summary>商品を選ぶときの1件。</summary>
public sealed record ProductOption(Guid Id, string Code, string Name, TaxCategory TaxCategory, decimal UnitPrice);

/// <summary>画面に出す、会社の設定。期0では会社名だけ。</summary>
public sealed record CompanyProfile(string CompanyName);

/// <summary>
/// 会社の設定の中身(「会社の設定」の画面に出して、直す)。
/// Version は、読み出したときの版。この中身をもとに保存するときに、そのまま渡す。
/// </summary>
public sealed record CompanySettingsDetail(
    string CompanyName,
    string? Address,
    string? Phone,
    string? RegistrationNumber,
    RoundingMode RoundingMode,
    RowVersion Version);

/// <summary>
/// 会社の設定を保存するときの入力(画面の中身)。
/// Version は、画面を開いたときの版。まだ会社の設定が無かった(初めて保存する)ときは null。
/// </summary>
public sealed record CompanySettingsUpdate(
    RowVersion? Version,
    string CompanyName,
    string? Address,
    string? Phone,
    string? RegistrationNumber,
    RoundingMode RoundingMode);

/// <summary>保存が通ったあとに返すもの。Version は、保存したあとの新しい版(続けて保存するときに渡す)。</summary>
public sealed record CompanySettingsSaved(RowVersion Version);
