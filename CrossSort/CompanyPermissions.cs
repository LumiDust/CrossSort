namespace CrossSort;

// 沿用既有配置类型名。按角色保存目标与限额，整理预设不会覆盖它们。
public sealed class CompanyPermissions
{
    public HashSet<uint> DeliveryIds {get;set;}=[];
    public HashSet<uint> DeliveryExcluded {get;set;}=[];
    // 旧配置仍在背包达到调用方目标时停止，单次最多覆盖主背包的 140 格。
    public int DeliveryLimit {get;set;}=140;
    public int DeliveryMinLevel {get;set;}=1;
    public int DeliveryMaxLevel {get;set;}=9999;
    public uint Product {get;set;}
    public int Reserve {get;set;}=50000;
    public int Limit {get;set;}=20;
    public LoopAccess Maintenance {get;set;}=new();

    internal bool ValidExchange=>Product is >0 and <1000000 && Limit is >=1 and <=99 && Reserve is >=0 and <=99999;

    internal DeliveryRules Delivery=>new(DeliveryLimit,DeliveryMinLevel,DeliveryMaxLevel,DeliveryExcluded,DeliveryIds,true);
    internal bool ValidDelivery=>Delivery.Valid;
    internal bool Listed(uint item)=>Delivery.Listed(item);
    internal bool DeliveryTarget(uint item,uint level)=>Delivery.Target(item,level);
}

// 旧版白名单缺失时仍然拒绝交装。只有新请求明确提供的规则可以使用纯黑名单。
internal readonly record struct DeliveryRules(int Limit,int Min,int Max,IReadOnlySet<uint>? Excluded,
    IReadOnlySet<uint>? Included=null,bool RequireWhitelist=false)
{
    internal bool Valid=>Limit is >=1 and <=140 && LoopAccess.ValidRange(Min,Max) &&
        Excluded!=null && (!RequireWhitelist || Included!=null);
    internal bool Listed(uint item)=>item is >0 and <1000000 && Excluded?.Contains(item)==false &&
        (!RequireWhitelist || Included?.Contains(item)==true);
    internal bool Target(uint item,uint level)=>Valid && Listed(item) && level>=Min && level<=Max;
}

internal enum DeliveryExit { Wait,CloseMenu,Done,UnexpectedReward }

internal sealed record CompanyTask(string Id,ulong Owner,byte Company,bool Purchase,uint Product,
    int Reserve,int Quantity,int Threshold,int Slots)
{
    private DeliveryRules? RequestRules {get;init;}
    internal bool IsGeneral=>RequestRules.HasValue;
    internal DeliveryRules Delivery(CompanyPermissions? legacy)=>RequestRules ?? legacy?.Delivery ?? default;

    internal static CompanyTask? Parse(string raw)=>Parse(raw,false);
    internal static CompanyTask? ParseGeneral(string raw)=>Parse(raw,true);

    private static CompanyTask? Parse(string raw,bool general)
    {
        if(string.IsNullOrEmpty(raw) || raw.Length>(general?4096:160))return null;
        var p=raw.Split('|');
        if(p.Length!=(general?13:9))return null;
        if(general && p[1..12].Any(s=>s.Length==0 || !s.All(char.IsAsciiDigit)))return null;
        if(p[0].Length!=32 || !Guid.TryParseExact(p[0],"N",out var id) || id==Guid.Empty ||
           !ulong.TryParse(p[1],out var owner) || owner==0 ||
           !byte.TryParse(p[2],out var company) || company is <1 or >3 || p[3] is not ("0" or "1") ||
           !uint.TryParse(p[4],out var product) || product>999999 ||
           !int.TryParse(p[5],out var keep) || keep is <0 or >99999 ||
           !int.TryParse(p[6],out var max) || max is <1 or >99 ||
           !int.TryParse(p[7],out var threshold) || threshold is <0 or >99999 ||
           !int.TryParse(p[8],out var slots) || slots is <0 or >140)return null;
        var task=new CompanyTask(p[0],owner,company,p[3]=="1",product,keep,max,threshold,slots);
        if(!general)return task;
        if(!int.TryParse(p[9],out int limit) || !int.TryParse(p[10],out int minLevel) ||
           !int.TryParse(p[11],out int maxLevel))return null;
        if(task.Purchase)
        {
            if(product==0 || threshold<=keep || slots!=0 || limit!=1 || minLevel!=1 || maxLevel!=9999 ||
               p[12].Length!=0)return null;
        }
        else if(slots==0)return null;
        HashSet<uint> excluded=[];
        if(p[12].Length!=0)
        {
            foreach(var value in p[12].Split(','))
                if(value.Length is <1 or >6 || !value.All(char.IsAsciiDigit) ||
                   !uint.TryParse(value,out uint item) || item is 0 or >999999 ||
                   excluded.Count>=512 || !excluded.Add(item))return null;
        }
        var rules=new DeliveryRules(limit,minLevel,maxLevel,excluded);
        return rules.Valid ? task with {RequestRules=rules} : null;
    }

    internal bool Allowed(CompanyPermissions? access,ulong owner,uint company)
    {
        if(owner!=Owner || company!=Company)return false;
        if(RequestRules is {} rules)return Purchase ? Product>0 && Threshold>Reserve : Slots>0 && rules.Valid;
        if(access==null)return false;
        if(!Purchase)return Slots>0 && access.ValidDelivery && access.DeliveryIds?.Any(access.Listed)==true;
        return access.ValidExchange && Product==access.Product && Threshold>Math.Max(Reserve,access.Reserve);
    }

    internal (int Reserve,int Limit) ExchangeTerms(CompanyPermissions? legacy)=>IsGeneral
        ? (Reserve,Quantity) : (Math.Max(Reserve,legacy!.Reserve),Math.Min(Quantity,legacy.Limit));

    internal bool NeedsDelivery(CompanyPermissions? access,int completed,int free)
    {
        var rules=Delivery(access);
        return !Purchase && rules.Valid && completed>=0 && completed<rules.Limit && free>=0 && free<Slots;
    }

    // 完成有效扫描后，通用交装可在未交任何装备时收尾，包括军票容量不足。
    internal bool CanFinishDelivery(int completed,bool scanned)=>
        !Purchase && (completed>0 || completed==0 && IsGeneral && scanned);

    internal static DeliveryExit ExitDelivery(bool supplyVisible,bool rewardVisible,bool menuVisible,
        bool menuReady,bool leaving,bool idle)
    {
        if(rewardVisible)return DeliveryExit.UnexpectedReward;
        if(supplyVisible)return DeliveryExit.Wait;
        if(menuVisible)return menuReady && !leaving?DeliveryExit.CloseMenu:DeliveryExit.Wait;
        return idle?DeliveryExit.Done:DeliveryExit.Wait;
    }

    internal string CompletionNotice(int completed,bool capacityBlocked=false)
    {
        if(!IsGeneral || Purchase)return "本次军团维护已完成。";
        if(capacityBlocked)return $"军票容量不足，已跳过剩余装备。本次交装 {completed} 件。";
        return completed==0 ? "本次交装 0 件，没有符合条件的装备。" : $"本次已交装 {completed} 件。";
    }

    // 只有已核实一笔且正等待结算刷新时才可重新绑定新列表，且必须仍为背包稀有品页。
    internal static bool CanResumeDelivery(int completed,int tab,int filter,bool rewardVisible)=>
        completed>0 && tab==2 && filter==2 && !rewardVisible;

    // 切换到稀有品报酬页时国服会隐藏筹备列表。确认时必须重新锁定同一背包格及余额。
    internal static bool SameDelivery(uint item,int page,int slot,int seals,int free,int reward,
        uint actualItem,int actualPage,int actualSlot,int currentSeals,int currentFree,uint shownReward)=>
        item!=0 && actualItem==item && page is >=0 and <4 && actualPage==page && slot is >=0 and <35 &&
        actualSlot==slot && seals==currentSeals && free==currentFree && reward>0 && shownReward==reward;

    internal static bool Eligible(DeliveryRules rules,uint item,uint level,int bag,int slot,int quantity,
        bool protectedItem,bool modified) =>
        rules.Target(item,level) && bag is >=0 and <4 &&
        slot is >=0 and <35 && quantity==1 && !protectedItem && !modified;

    internal static bool ValidSeals(int balance,int cap)=>cap is >0 and <=100000 && balance>=0 && balance<=cap;
    internal static bool ValidReward(int reward)=>reward is >0 and <=10000;
    internal static bool RewardFits(int reward,int balance,int cap)=>
        ValidReward(reward) && ValidSeals(balance,cap) &&
        // 留出军票加成空间，绝不自动确认溢出警告。
        cap-balance>=(reward*3+1)/2;

    internal static bool CanDeliver(DeliveryRules rules,uint item,uint level,int bag,int slot,int quantity,
        bool protectedItem,bool modified,int reward,int balance,int cap) =>
        Eligible(rules,item,level,bag,slot,quantity,protectedItem,modified) && RewardFits(reward,balance,cap);
}
