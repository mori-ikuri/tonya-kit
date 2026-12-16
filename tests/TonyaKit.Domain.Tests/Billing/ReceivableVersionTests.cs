using TonyaKit.Domain.Billing;

namespace TonyaKit.Domain.Tests.Billing;

/// <summary>
/// 売掛の版(得意先ごとに1行)。入金の登録と、請求書の取り消し・出し直しが、同じ作業のまとまりの中で進める。
/// </summary>
public class ReceivableVersionTests
{
    [Fact(DisplayName = "売掛の版の、はじめの行は、その得意先のもので、まだ1回も進めていない")]
    public void Starts_for_the_customer_without_any_advance()
    {
        var customerId = Guid.CreateVersion7();

        var version = ReceivableVersion.StartFor(customerId);

        Assert.Equal((customerId, 0L), (version.CustomerId, version.Revision));
    }

    [Fact(DisplayName = "売掛の版は、進めるたびに、1つ進む")]
    public void Advance_adds_one()
    {
        var version = ReceivableVersion.StartFor(Guid.CreateVersion7());

        version.Advance();
        Assert.Equal(1L, version.Revision);

        version.Advance();
        Assert.Equal(2L, version.Revision);
    }
}
