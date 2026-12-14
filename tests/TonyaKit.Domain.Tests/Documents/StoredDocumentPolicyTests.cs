using TonyaKit.Domain.Auth;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Domain.Tests.Documents;

/// <summary>保存した書類の差し替えを、だれが・どの種類にできるか(docs/phase-1.md 1-4 の受け入れの線5)。</summary>
public class StoredDocumentPolicyTests
{
    [Theory(DisplayName = "差し替えは、経理と管理者だけができる")]
    [InlineData(UserRole.Office, false)]
    [InlineData(UserRole.Accounting, true)]
    [InlineData(UserRole.Sales, false)]
    [InlineData(UserRole.Admin, true)]
    [InlineData(UserRole.Warehouse, false)]
    [InlineData(UserRole.Partner, false)]
    public void Only_accounting_and_admin_may_replace(string role, bool expected)
    {
        Assert.Equal(expected, StoredDocumentPolicy.MayReplace([role]));
    }

    [Fact(DisplayName = "どの役も、差し替えてよいかが決まっている(経理と管理者の2つだけが、よい)")]
    public void Every_role_is_decided()
    {
        Assert.Equal(
            [UserRole.Accounting, UserRole.Admin],
            UserRole.All.Where(role => StoredDocumentPolicy.MayReplace([role])));
    }

    [Fact(DisplayName = "役の無い人は、差し替えられない")]
    public void No_role_may_not_replace()
    {
        Assert.False(StoredDocumentPolicy.MayReplace([]));
    }

    [Fact(DisplayName = "役をいくつか持つ人は、どれか1つが経理か管理者なら、差し替えられる")]
    public void Any_of_several_roles_is_enough()
    {
        Assert.True(StoredDocumentPolicy.MayReplace([UserRole.Office, UserRole.Accounting]));
        Assert.False(StoredDocumentPolicy.MayReplace([UserRole.Office, UserRole.Sales]));
    }

    [Theory(DisplayName = "受け取った書類(注文書・仕入先の請求書)は差し替えられ、自社の写し(請求書・納品書)は差し替えない")]
    [InlineData(StoredDocumentType.OrderDocument, true)]
    [InlineData(StoredDocumentType.SupplierInvoice, true)]
    [InlineData(StoredDocumentType.Invoice, false)]
    [InlineData(StoredDocumentType.DeliveryNote, false)]
    public void Own_copies_cannot_be_replaced(StoredDocumentType documentType, bool expected)
    {
        Assert.Equal(expected, StoredDocumentPolicy.CanBeReplaced(documentType));
    }

    [Fact(DisplayName = "どの種類も、差し替えられるかが決まっている(種類を足したら、ここで決め忘れが分かる)")]
    public void Every_document_type_is_decided()
    {
        Assert.Equal(
            [StoredDocumentType.OrderDocument, StoredDocumentType.SupplierInvoice],
            Enum.GetValues<StoredDocumentType>().Where(StoredDocumentPolicy.CanBeReplaced));
    }

    [Fact(DisplayName = "知らない種類を聞くのは、プログラムのまちがい(例外)")]
    public void Unknown_document_type_is_a_programming_error()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => StoredDocumentPolicy.CanBeReplaced((StoredDocumentType)99));
    }
}
