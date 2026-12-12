namespace TonyaKit.Infrastructure.Persistence;

/// <summary>
/// DBの読み書きの構成のうち、テストのためのもの(ふだんは使わない)。
/// </summary>
public static class DatabaseSettings
{
    /// <summary>
    /// いくつもの集まりを1つの文で読む読み出し(EF Core の知らせ MultipleCollectionIncludeWarning)を、例外にするかの構成の名前。
    /// 値は true か false(既定は false。製品のアプリは、いままでどおり知らせ(Warning の記録)のまま)。
    /// 筋書きのテストが、3つのアプリと開発の道具に true を渡し、集まりごとに文を分ける(AsSplitQuery)のを忘れた読み出しを、
    /// その場で見つける(3つのアプリは別のプロセスなので、構成で渡す)。
    /// </summary>
    public const string ThrowOnMultipleCollectionIncludeKey = "Database:ThrowOnMultipleCollectionInclude";

    /// <summary>
    /// 同じ構成を、環境変数で渡すときの名前(Database__ThrowOnMultipleCollectionInclude)。
    /// 環境変数の構成は、名前の "__" を、構成の名前の区切りの ":" として読むので、構成の名前の ":" を "__" に変えて作る。
    /// 2つを別々に手で書くと、片方だけ直したときに、筋書きのテストで黙って効かなくなるため、キーから作る
    /// (2つの関係を確かめるテストを足すより、単純なため)。
    /// </summary>
    public static readonly string ThrowOnMultipleCollectionIncludeEnvironmentVariable =
        ThrowOnMultipleCollectionIncludeKey.Replace(":", "__", StringComparison.Ordinal);
}
