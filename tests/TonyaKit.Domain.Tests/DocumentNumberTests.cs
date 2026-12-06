namespace TonyaKit.Domain.Tests;

/// <summary>伝票の番号の形(種類の頭 + 年月 + 連番)。</summary>
public class DocumentNumberTests
{
    [Fact(DisplayName = "受注の番号は SO-年月-連番4桁 になる")]
    public void Format_SalesOrder()
    {
        var number = DocumentNumber.Format(DocumentNumber.SalesOrderPrefix, new DateOnly(2027, 1, 4), 1);

        Assert.Equal("SO-2701-0001", number);
    }

    [Fact(DisplayName = "出荷の番号は SH-年月-連番4桁 になる")]
    public void Format_Shipment()
    {
        var number = DocumentNumber.Format(DocumentNumber.ShipmentPrefix, new DateOnly(2026, 12, 31), 42);

        Assert.Equal("SH-2612-0042", number);
    }

    [Fact(DisplayName = "連番が9999を超えたら、桁を増やして続ける")]
    public void Format_SerialOverFourDigits()
    {
        var number = DocumentNumber.Format("SO", new DateOnly(2027, 1, 4), 10000);

        Assert.Equal("SO-2701-10000", number);
    }

    [Fact(DisplayName = "連番が1より小さいのは、プログラムのまちがいとして例外にする")]
    public void Format_SerialBelowOne_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => DocumentNumber.Format("SO", new DateOnly(2027, 1, 4), 0));
    }
}
