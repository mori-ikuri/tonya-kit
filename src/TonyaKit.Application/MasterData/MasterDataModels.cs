using TonyaKit.Domain.MasterData;

namespace TonyaKit.Application.MasterData;

/// <summary>得意先を選ぶときの1件。</summary>
public sealed record CustomerOption(Guid Id, string Code, string Name);

/// <summary>商品を選ぶときの1件。</summary>
public sealed record ProductOption(Guid Id, string Code, string Name, TaxCategory TaxCategory, decimal UnitPrice);

/// <summary>画面に出す、会社の設定。期0では会社名だけ。</summary>
public sealed record CompanyProfile(string CompanyName);
