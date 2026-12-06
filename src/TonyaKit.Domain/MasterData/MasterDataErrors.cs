namespace TonyaKit.Domain.MasterData;

public static class MasterDataErrors
{
    public static readonly Error CodeRequired = new("master_data.code_required", "コードを入れてください。");
    public static readonly Error NameRequired = new("master_data.name_required", "名前を入れてください。");
    public static readonly Error InvalidUnitPrice = new("master_data.invalid_unit_price", "単価は0以上で、小数は2桁までです。");
}
