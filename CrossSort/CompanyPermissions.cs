namespace CrossSort;

// 授权单独按角色保存，不能随整理预设导入、复制或重置。
public sealed class CompanyPermissions
{
    public bool AllowDelivery {get;set;}
    public HashSet<uint> DeliveryIds {get;set;}=[];
    public bool AllowPurchase {get;set;}
    public uint Product {get;set;}
    public int Reserve {get;set;}=50000;
    public int Limit {get;set;}=20;
    public LoopAccess Maintenance {get;set;}=new();
}

internal sealed record CompanyTask(string Id,ulong Owner,byte Company,bool Purchase,uint Product,
    int Reserve,int Quantity,int Threshold,int Slots)
{
    internal static CompanyTask? Parse(string raw)
    {
        if(string.IsNullOrEmpty(raw) || raw.Length>160)return null;
        var p=raw.Split('|');
        if(p.Length!=9 || !Guid.TryParseExact(p[0],"N",out var id) || id==Guid.Empty ||
           !ulong.TryParse(p[1],out var owner) || owner==0 ||
           !byte.TryParse(p[2],out var company) || company is <1 or >3 || p[3] is not ("0" or "1") ||
           !uint.TryParse(p[4],out var product) || product>999999 ||
           !int.TryParse(p[5],out var keep) || keep is <0 or >99999 ||
           !int.TryParse(p[6],out var max) || max is <1 or >99 ||
           !int.TryParse(p[7],out var threshold) || threshold is <0 or >99999 ||
           !int.TryParse(p[8],out var slots) || slots is <0 or >140)return null;
        return new(p[0],owner,company,p[3]=="1",product,keep,max,threshold,slots);
    }

    internal bool Allowed(CompanyPermissions? access,ulong owner,uint company)
    {
        if(access==null || owner!=Owner || company!=Company)return false;
        if(!Purchase)return Slots>0 && access.AllowDelivery && access.DeliveryIds is {Count:>0};
        return access.AllowPurchase && Product!=0 && Product==access.Product && access.Limit is >=1 and <=99 &&
            access.Reserve is >=0 and <=99999 && Threshold>Math.Max(Reserve,access.Reserve);
    }

    internal static bool CanDeliver(CompanyPermissions access,uint item,int bag,int slot,int quantity,
        bool protectedItem,bool modified,int reward,int balance,int cap) =>
        access.AllowDelivery && item>0 && access.DeliveryIds.Contains(item) && bag is >=0 and <4 &&
        slot is >=0 and <35 && quantity==1 && !protectedItem && !modified &&
        reward is >0 and <=10000 && balance>=0 && cap>balance && cap<=100000 &&
        // 留出军票加成空间，绝不自动确认溢出警告。
        cap-balance>=(reward*3+1)/2;
}
