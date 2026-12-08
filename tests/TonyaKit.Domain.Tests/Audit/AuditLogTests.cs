using TonyaKit.Domain.Audit;

namespace TonyaKit.Domain.Tests.Audit;

/// <summary>監査の記録を作るときの決まり。中身はプログラムが作るので、反していれば例外にする。</summary>
public class AuditLogTests
{
    private static readonly Guid ActorId = Guid.CreateVersion7();
    private static readonly Guid TargetId = Guid.CreateVersion7();

    [Fact(DisplayName = "記録は、だれが・いつ(UTC)・何に・何をした・前と後を持つ")]
    public void Create_keeps_who_when_what_and_contents()
    {
        var at = new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9));

        var log = AuditLog.Create(
            Guid.CreateVersion7(), at, ActorId, "管理者(見本)", AuditTargetType.SalesOrder, TargetId, "SO-2701-0001",
            AuditAction.Confirm, """{"Status":"Draft"}""", """{"Status":"Confirmed"}""");

        Assert.Equal(new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero), log.OccurredAt);
        Assert.Equal(TimeSpan.Zero, log.OccurredAt.Offset);
        Assert.Equal(ActorId, log.ActorUserId);
        Assert.Equal("管理者(見本)", log.ActorName);
        Assert.Equal(AuditTargetType.SalesOrder, log.TargetType);
        Assert.Equal(TargetId, log.TargetId);
        Assert.Equal("SO-2701-0001", log.TargetNumber);
        Assert.Equal(AuditAction.Confirm, log.Action);
        Assert.Equal("""{"Status":"Draft"}""", log.Before);
        Assert.Equal("""{"Status":"Confirmed"}""", log.After);
    }

    [Fact(DisplayName = "だれが・何に・後の中身が欠けた記録は、作れない")]
    public void Missing_parts_are_rejected()
    {
        var at = DateTimeOffset.UnixEpoch;

        Assert.ThrowsAny<ArgumentException>(() => AuditLog.Create(
            Guid.CreateVersion7(), at, ActorId, " ", AuditTargetType.Shipment, TargetId, null, AuditAction.Confirm, null, "{}"));
        Assert.ThrowsAny<ArgumentException>(() => AuditLog.Create(
            Guid.CreateVersion7(), at, Guid.Empty, "倉庫(見本)", AuditTargetType.Shipment, TargetId, null, AuditAction.Confirm, null, "{}"));
        Assert.ThrowsAny<ArgumentException>(() => AuditLog.Create(
            Guid.CreateVersion7(), at, ActorId, "倉庫(見本)", AuditTargetType.Shipment, Guid.Empty, null, AuditAction.Confirm, null, "{}"));
        Assert.ThrowsAny<ArgumentException>(() => AuditLog.Create(
            Guid.CreateVersion7(), at, ActorId, "倉庫(見本)", AuditTargetType.Shipment, TargetId, null, AuditAction.Confirm, "{}", null));
        Assert.ThrowsAny<ArgumentException>(() => AuditLog.Create(
            Guid.CreateVersion7(), at, ActorId, "倉庫(見本)", (AuditTargetType)99, TargetId, null, AuditAction.Confirm, null, "{}"));
        Assert.ThrowsAny<ArgumentException>(() => AuditLog.Create(
            Guid.CreateVersion7(), at, ActorId, "倉庫(見本)", AuditTargetType.Shipment, TargetId, null, (AuditAction)99, null, "{}"));
    }
}
