using CrossSort;

internal static class CompanyTaskTests
{
    internal static void Run(Action<bool,string> test)
    {
        var prefix=Guid.NewGuid().ToString("N")+"|9001|2|";
        var turn=CompanyTask.Parse(prefix+"0|0|50000|99|70000|10")!;
        var buy=CompanyTask.Parse(prefix+"1|21072|50000|99|70000|10")!;
        var access=new CompanyPermissions();
        test(!turn.Allowed(access,9001,2) && !buy.Allowed(access,9001,2),"军团授权默认全关");
        access.AllowDelivery=true;
        test(!turn.Allowed(access,9001,2),"未列出装备时不交纳");
        access.DeliveryIds.Add(123);
        test(turn.Allowed(access,9001,2) && !turn.Allowed(access,9002,2) && !turn.Allowed(access,9001,3)
            && !buy.Allowed(access,9001,2),"仅允许本角色、本军团、指定动作");
        access.AllowPurchase=true;
        test(!buy.Allowed(access,9001,2),"不接受未授权商品");
        access.Product=21072;
        test(buy.Allowed(access,9001,2),"接受正确的商品");
        access.Reserve=71000;
        test(!buy.Allowed(access,9001,2),"保留值冲突时不执行");
        test(CompanyTask.Parse("x")==null && CompanyTask.Parse(prefix+"2|0|0|0|0|0")==null &&
            CompanyTask.Parse(prefix+"1|21072|-1|99|70000|10")==null &&
            CompanyTask.Parse(prefix+"1|21072|0|100|70000|10")==null,"拒绝无效参数");
        bool Safe(uint item=123,int bag=1,int slot=0,int qty=1,bool protect=false,bool modified=false,int seals=1000)
            =>CompanyTask.CanDeliver(access,item,bag,slot,qty,protect,modified,2000,seals,90000);
        test(Safe() && !Safe(124) && !Safe(bag:4) && !Safe(slot:35) && !Safe(qty:2) && !Safe(protect:true) &&
            !Safe(modified:true) && !Safe(seals:87999),"交装检查容器、槽位、改造、保留规则、数量与军票容量");
    }
}
