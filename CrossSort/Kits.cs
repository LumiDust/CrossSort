namespace CrossSort;

// Preserve persisted values. The previous Ctrl-only mode (0) migrates to Always.
public enum StockHintMode { Off=1, Owned=2, Always=3 }

public sealed class SupplyKit
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Name {get;set;}="新清单";
    public bool Active {get;set;}
    public Dictionary<uint,KitAmount> Items {get;set;}=[];

    internal static SupplyKit Capture(string name,IEnumerable<Stack?> bag,Func<uint,bool>? include=null)
    {
        var kit=new SupplyKit{Name=name};
        foreach(var group in bag.OfType<Stack>().Where(x=>!x.Locked && x.Id>19).GroupBy(x=>x.Id))
        {
            if(include!=null && !include(group.Key))continue;
            int h=group.Where(x=>x.Hq).Sum(x=>x.Count),n=group.Where(x=>!x.Hq).Sum(x=>x.Count);
            kit.Items[group.Key]=new(h+n,h,n);
        }
        return kit;
    }
}

internal sealed class KitCopyDraft
{
    internal readonly SupplyKit Source;
    internal readonly HashSet<uint> Craftable;
    internal readonly HashSet<uint> Selected=[];
    internal string Query="";
    internal int Filter;

    internal KitCopyDraft(SupplyKit source,Func<uint,bool> hasRecipe)
    {
        Source=source;
        Craftable=source.Items.Keys.Where(hasRecipe).ToHashSet();
    }

    internal IEnumerable<uint> Visible(Func<uint,string> name)
    {
        string term=Query.Trim();
        foreach(uint id in Source.Items.Keys)
        {
            if(Filter==1 && !Craftable.Contains(id) || Filter==2 && Craftable.Contains(id) ||
               Filter==3 && !Selected.Contains(id))continue;
            if(term=="" || id.ToString().Contains(term) || name(id).Contains(term,StringComparison.OrdinalIgnoreCase))
                yield return id;
        }
    }

    internal SupplyKit? Build(SupplyKit current)
    {
        if(Selected.Count==0 || Selected.Any(id=>!Source.Items.TryGetValue(id,out var q) ||
            current.Items.GetValueOrDefault(id)!=q))return null;
        return new(){Items=Source.Items.Where(p=>Selected.Contains(p.Key)).ToDictionary()};
    }
}

// Minimum holdings, not consumption. A specific grade also counts towards
// any-grade targets. Repeated demands of the same grade share their stock.
public sealed record KitAmount(int Total,int Hq=0,int Nq=0)
{
    // A separate any-grade list still needs its full quantity even if
    // another list's required grade is unavailable. Derived, never saved.
    internal int AnyFloor {get;init;}=Total>Hq+Nq?Total:0;
    // A separate flexible list must still be satisfied when the bag rule
    // excludes another list's required grade. Preserve that overlapping floor.
    internal KitAmount ForQuality(Quality? quality)=>quality switch
    {
        Quality.HqOnly=>new(Total,Total-Nq,Nq){AnyFloor=Nq>0?AnyFloor:0},
        Quality.NqOnly=>new(Total,Hq,Total-Hq){AnyFloor=Hq>0?AnyFloor:0},
        _=>this
    };
    internal KitAmount Union(KitAmount other)
    {
        int h=Math.Max(Hq,other.Hq),n=Math.Max(Nq,other.Nq);
        return new(Math.Max(h+n,Math.Max(Total,other.Total)),h,n){AnyFloor=Math.Max(AnyFloor,other.AnyFloor)};
    }
    internal MaterialMix Mix=>new(Hq,Nq,0,0){AnyFloor=AnyFloor};
    internal StockIpc.Goal BandGoal(uint id,int independent)
    {
        var merged=Union(new(independent));
        return new(id,merged.Total){Exact=merged.Mix};
    }
    internal bool Includes(bool hq)=>Total>Hq+Nq || (hq?Hq:Nq)>0;
    // For a quality-neutral keep, substitute local units of the required
    // grade before reserving extra slots. Never exchange pinned holdings.
    internal (int Hq,int Nq) Reserve((int Hq,int Nq) available,(int Hq,int Nq) kept,bool share,Quality quality)
    {
        var (ah,an)=available;
        var (h,n)=kept;
        if(share)
        {
            int shift=Math.Min(Math.Max(0,Math.Min(ah,Hq)-h),Math.Max(0,n-Nq))-
                Math.Min(Math.Max(0,Math.Min(an,Nq)-n),Math.Max(0,h-Hq));
            h+=shift;n-=shift;
        }
        h=Math.Min(ah,Math.Max(Hq,h));n=Math.Min(an,Math.Max(Nq,n));
        if(quality==Quality.HqOnly)return (Math.Min(ah,Math.Max(h,AnyFloor)),n);
        if(quality==Quality.NqOnly)return (h,Math.Min(an,Math.Max(n,AnyFloor)));
        int extra=Math.Max(0,AnyFloor-h-n);
        // Keep NQ first for the flexible remainder, matching Restock.Count.
        return (Math.Min(ah,h+Math.Max(0,extra-(an-n))),Math.Min(an,n+extra));
    }
}

public sealed partial class Options
{
    public List<SupplyKit> Kits {get;set;}=[];
    private StockHintMode stockHints=StockHintMode.Always;
    public StockHintMode StockHints
    {
        get=>stockHints;
        set=>stockHints=Enum.IsDefined(value)?value:StockHintMode.Always;
    }
    public int FreeSlotTarget {get;set;}=20;
    public int? SpaceTarget {get;set;}
    public bool FreeByDefault {get;set;}
    public bool KitTopUp {get;set;}
    public bool KitAutoCraft {get;set;}
    public bool FoodKitActive {get;set;}
    public bool ArrangeBackpack {get;set;}
    public bool RefillBackpackKits {get;set;}=true;
    internal bool FoodRule(uint id,Func<uint,ItemFacts>? facts)=>!NoBag.Contains(id) &&
        facts?.Invoke(id).Category is 44 or 46;
    internal SupplyKit CaptureBagKit(IEnumerable<Stack?> slots,Func<uint,bool>? hasRecipe)=>
        SupplyKit.Capture("",slots,id=>!NoBag.Contains(id) && (hasRecipe==null || hasRecipe(id)));

    internal void NormalizeKits()
    {
        TrackedWeapons??=[];
        TrackedWeapons.RemoveWhere(id=>id is <=19 or >=1000000);
        StockBands??=[];
        foreach(var id in StockBands.Where(x=>x.Key<=19 || x.Value is not {Valid:true}).Select(x=>x.Key).ToList())
            StockBands.Remove(id);
        IdleDays=Math.Clamp(IdleDays,1,365);
        FreeSlotTarget=Math.Clamp(FreeSlotTarget,1,140);
        if(SpaceTarget is {} target)SpaceTarget=Math.Clamp(target,1,140);
        Kits??=[];
        Kits.RemoveAll(k=>k==null);
        NormalizeProfiles();
        foreach(var kit in Kits)
        {
            if(string.IsNullOrWhiteSpace(kit.Name))kit.Name="物资清单";
            kit.Items??=[];
            foreach(var (id,q) in kit.Items.ToArray())
                if(id<=19 || q==null || q.Total is <=0 or >999999 || q.Hq<0 || q.Nq<0 || (long)q.Hq+q.Nq>q.Total)
                    kit.Items.Remove(id);
        }
    }

    // One row per item. Keep the independently editable sources intact.
    internal IEnumerable<(uint Id,Rule? Common,KitAmount? Kit,bool Handy)> BagPreferences(bool onlyHandy=false)
    {
        var goals=KitGoals();
        IEnumerable<uint> ids=onlyHandy?Handy:Rules.Keys.Union(goals.Keys).Union(Handy);
        foreach(uint id in ids)
            if(!NoBag.Contains(id))yield return (id,Rules.GetValueOrDefault(id),goals.GetValueOrDefault(id),Handy.Contains(id));
    }

    internal Dictionary<uint,KitAmount> KitGoals(bool excludeExchange=false)
    {
        Dictionary<uint,KitAmount> result=[];
        foreach(var kit in Kits.Where(Enabled))
        foreach(var (id,amount) in kit.Items)
            if(!NoBag.Contains(id) && !(excludeExchange && IsExchangeKitRow(kit,id)))
                result[id]=result.TryGetValue(id,out var old)?old.Union(amount):amount;
        foreach(uint id in result.Keys.ToArray())
            result[id]=result[id].ForQuality(Rules.GetValueOrDefault(id)?.Quality);
        return result;
    }
    internal Dictionary<uint,KitAmount> KitQuantities(SupplyTree? supplies=null,Func<uint,ItemFacts>? facts=null)
    {
        var goals=KitGoals();
        if(UseFood)
            foreach(var (id,rule) in Rules)
            {
                if(rule.Amount<=0 || !rule.Refill || !FoodRule(id,facts))continue;
                var q=new KitAmount(rule.Amount).ForQuality(rule.Quality);
                goals[id]=goals.TryGetValue(id,out var old)?old.Union(q):q;
            }
        if(KitTopUp)
            foreach(uint id in goals.Keys.ToArray())
            {
                int total=Math.Max(Rules.GetValueOrDefault(id)?.Amount??0,
                    Math.Max(supplies?.Needs.GetValueOrDefault(id)??0,StockBands.GetValueOrDefault(id)?.High??0));
                if(total>0)goals[id]=goals[id].Union(new(total)).ForQuality(Rules.GetValueOrDefault(id)?.Quality);
            }
        return goals;
    }
    internal RecipeBatch KitBatch(SupplyTree? supplies=null,Func<uint,ItemFacts>? facts=null)
    {
        var goals=KitQuantities(supplies,facts);
        return new(new(0,0,1,[]),1)
        {
            External=true,FromKit=true,Pickup=goals.ToDictionary(p=>p.Key,p=>p.Value.Total),
            Mix=goals.ToDictionary(p=>p.Key,p=>p.Value.Mix)
        };
    }
}

internal sealed record QuickGoal(int FreeSlots=0,IReadOnlyDictionary<uint,KitAmount>? Returns=null)
{
    internal static QuickGoal Space(int slots)=>new(Math.Clamp(slots,1,140)){OnlySpace=true};
    internal bool OnlySpace {get;private init;}
    internal Guid ReceiptRun {get;init;}
    internal IReadOnlyDictionary<(uint,bool),ReturnLimit>? Limits {get;init;}
    internal bool Arrange {get;init;}
    internal bool Refill {get;init;}
    internal string Label=>OnlySpace?$"只存不取 · 留 {FreeSlots} 格":Limits!=null?"归还本次余量":Returns!=null?"清单归还":FreeSlots>0?$"背包 · 留空 {FreeSlots} 格":"背包整理";
    internal bool Allows(Stack x)=>Returns==null || Returns.TryGetValue(x.Id,out var amount) && amount.Includes(x.Hq);
}
