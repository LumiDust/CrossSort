namespace CrossSort;

// 独立操作按角色保存。通用 IPC 使用调用方提供的请求快照，不读取或覆盖这里的规则。
public sealed class CompanyProfile
{
    public HashSet<uint> Blacklist {get;set;}=[];
    public int DeliveryLimit {get;set;}=1;
    public int MinLevel {get;set;}=1;
    public int MaxLevel {get;set;}=9999;
    public bool UseSlots {get;set;}
    public int AtMostSlots {get;set;}=10;
    public uint Product {get;set;}
    public int Reserve {get;set;}=50000;
    public int Limit {get;set;}=1;
    public int Threshold {get;set;}=80000;

    internal bool ValidExchange=>Product is >0 and <1000000 && Limit is >=1 and <=99 &&
        Reserve is >=0 and <=99999 && Threshold>Reserve && Threshold<=99999;
    internal bool ValidDelivery=>new DeliveryRules(DeliveryLimit,MinLevel,MaxLevel,Blacklist).Valid &&
        Blacklist is {Count:<=512} && !Blacklist.Any(i=>i is 0 or >999999) &&
        (!UseSlots || AtMostSlots is >=0 and <=139);

    internal string? Request(ulong owner,uint company,bool purchase)
    {
        if(owner==0 || company is <1 or >3)return null;
        var id=Guid.NewGuid();
        if(purchase)return ValidExchange
            ? FormattableString.Invariant($"{id:N}|{owner}|{company}|1|{Product}|{Reserve}|{Limit}|{Threshold}|0|1|1|9999|")
            : null;
        if(!ValidDelivery)return null;
        // 引擎达到指定空格数就停止。界面填写的是仍可交装的最大空格数。
        int slots=UseSlots?AtMostSlots+1:140;
        return FormattableString.Invariant($"{id:N}|{owner}|{company}|0|0|0|1|0|{slots}|{DeliveryLimit}|{MinLevel}|{MaxLevel}|{string.Join(',',Blacklist.Order())}");
    }
}
