namespace TonyaKit.Application.Auth;

/// <summary>取引先の利用者が、どの得意先に結びついているかを引く口。</summary>
public interface IPartnerDirectory
{
    /// <summary>その利用者が結びついている得意先の Id。結びついていなければ null。</summary>
    Task<Guid?> FindCustomerIdAsync(Guid userId, CancellationToken cancellationToken = default);
}
