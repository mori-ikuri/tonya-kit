using TonyaKit.Domain.Inventory;

namespace TonyaKit.Domain.Tests.Inventory;

/// <summary>倉庫と棚。</summary>
public class WarehouseTests
{
    [Fact(DisplayName = "倉庫は、コードと名前で作り、棚を足せる(前後の空白は落とす)")]
    public void Creates_a_warehouse_with_locations()
    {
        var warehouse = Warehouse.Create(Guid.CreateVersion7(), " W01 ", " 本社倉庫 ").Value;

        var first = warehouse.AddLocation(Guid.CreateVersion7(), " A-01 ");
        var second = warehouse.AddLocation(Guid.CreateVersion7(), "B-01");

        Assert.Equal("W01", warehouse.Code);
        Assert.Equal("本社倉庫", warehouse.Name);
        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal(["A-01", "B-01"], warehouse.Locations.Select(location => location.Code));
        Assert.All(warehouse.Locations, location => Assert.Equal(warehouse.Id, location.WarehouseId));
    }

    [Fact(DisplayName = "同じ倉庫に、同じコードの棚は足せない")]
    public void Location_codes_are_unique_in_a_warehouse()
    {
        var warehouse = Warehouse.Create(Guid.CreateVersion7(), "W01", "本社倉庫").Value;
        Assert.True(warehouse.AddLocation(Guid.CreateVersion7(), "A-01").IsSuccess);

        Assert.Equal(InventoryErrors.DuplicateLocationCode, warehouse.AddLocation(Guid.CreateVersion7(), " A-01").Error);
        Assert.Single(warehouse.Locations);
    }

    [Theory(DisplayName = "コードと名前は要る。長すぎるものは作れない")]
    [InlineData("", "本社倉庫", "inventory.code_required")]
    [InlineData("W0000000000000000000X", "本社倉庫", "inventory.code_too_long")]
    [InlineData("W01", " ", "inventory.name_required")]
    public void Code_and_name_are_required(string code, string name, string expectedCode)
    {
        Assert.Equal(expectedCode, Warehouse.Create(Guid.CreateVersion7(), code, name).Error?.Code);
    }

    [Fact(DisplayName = "名前は100文字まで、棚のコードは20文字まで")]
    public void Lengths_are_limited()
    {
        Assert.Equal(
            InventoryErrors.NameTooLong,
            Warehouse.Create(Guid.CreateVersion7(), "W01", new string('倉', 101)).Error);

        var warehouse = Warehouse.Create(Guid.CreateVersion7(), "W01", new string('倉', 100)).Value;
        Assert.True(warehouse.AddLocation(Guid.CreateVersion7(), new string('A', 20)).IsSuccess);
        Assert.Equal(InventoryErrors.CodeTooLong, warehouse.AddLocation(Guid.CreateVersion7(), new string('B', 21)).Error);
        Assert.Equal(InventoryErrors.CodeRequired, warehouse.AddLocation(Guid.CreateVersion7(), "").Error);
    }
}
