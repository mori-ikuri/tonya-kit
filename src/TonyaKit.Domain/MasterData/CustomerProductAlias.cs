namespace TonyaKit.Domain.MasterData;

/// <summary>
/// 呼び名の表の1行(得意先の書き方 → 自社の商品)。得意先が注文書に書いてくる品名が、自社のどの商品のことかを結びつける。
/// 注文書の取り込みで、人が商品を直して確定したときに覚え(あれば変え)、次の下書きでは、読み取り役の候補より先に当てる。
/// 書き方は、そろえた形(<see cref="NormalizeWrittenName"/>)で持ち、得意先ごとに同じ書き方は1つだけ(DBの一意の索引でも守る)。
/// </summary>
public sealed class CustomerProductAlias
{
    /// <summary>書き方の長さの上限(そろえたあとの長さ)。</summary>
    public const int WrittenNameMaxLength = 200;

    // 保存の仕組みが読み出すときに使う
    private CustomerProductAlias()
    {
        WrittenName = null!;
    }

    private CustomerProductAlias(Guid id, Guid customerId, string writtenName, Guid productId, DateTimeOffset createdAt)
    {
        Id = id;
        CustomerId = customerId;
        WrittenName = writtenName;
        ProductId = productId;
        CreatedAt = createdAt.ToUniversalTime();
        UpdatedAt = CreatedAt;
    }

    public Guid Id { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>得意先の書き方(注文書に書いてある品名を、そろえた形)。</summary>
    public string WrittenName { get; private set; }

    /// <summary>その書き方が指す、自社の商品。</summary>
    public Guid ProductId { get; private set; }

    /// <summary>作った時刻(UTC)。</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>変えた時刻(UTC)。作ったときは、作った時刻と同じ。</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// 呼び名を作る。書き方は、そろえてから持つ。そろえたあとが空・200文字を超える・そろえられない文字を含むなら、失敗を返す。
    /// 得意先と商品は、プログラムが渡すもので、空はプログラムのまちがい(例外にする)。
    /// </summary>
    public static Result<CustomerProductAlias> Create(
        Guid id, Guid customerId, string? writtenName, Guid productId, DateTimeOffset createdAt)
    {
        if (customerId == Guid.Empty)
        {
            throw new ArgumentException("得意先を渡してください。", nameof(customerId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("商品を渡してください。", nameof(productId));
        }

        var normalized = NormalizeWrittenName(writtenName);
        if (normalized.IsFailure)
        {
            return normalized.Error;
        }

        return new CustomerProductAlias(id, customerId, normalized.Value, productId, createdAt);
    }

    /// <summary>結びつける商品を変える。いまと同じ商品なら、何も変えない(変えた時刻も進めない)。</summary>
    public void ChangeProduct(Guid productId, DateTimeOffset changedAt)
    {
        if (productId == Guid.Empty)
        {
            throw new ArgumentException("商品を渡してください。", nameof(productId));
        }

        if (productId == ProductId)
        {
            return;
        }

        ProductId = productId;
        UpdatedAt = changedAt.ToUniversalTime();
    }

    /// <summary>
    /// 書き方を、比べられる形にそろえる:NFKC(全角の英数字・記号・空白を半角に、半角のカタカナを全角に)→ 前後の空白を除く →
    /// 続く空白(全角の空白・タブ・改行を含む)を、半角の空白1つにする。
    /// そろえたあとが空か、200文字を超えるか、そろえられない文字(対になっていないサロゲートなど)を含むなら、失敗を返す。
    /// </summary>
    public static Result<string> NormalizeWrittenName(string? writtenName)
    {
        var normalized = WrittenText.Normalize(writtenName ?? string.Empty);
        if (normalized is null)
        {
            return MasterDataErrors.AliasWrittenNameInvalid;
        }

        if (normalized.Length == 0)
        {
            return MasterDataErrors.AliasWrittenNameRequired;
        }

        if (normalized.Length > WrittenNameMaxLength)
        {
            return MasterDataErrors.AliasWrittenNameTooLong;
        }

        return normalized;
    }
}
