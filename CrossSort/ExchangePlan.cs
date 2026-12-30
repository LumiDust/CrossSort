namespace CrossSort;

public sealed partial class Options
{
    // Each ID is an exact item, not a job or rank inferred from a later stage.
    public HashSet<uint> TrackedWeapons {get;set;}=[];
}

// Orders are consumable costs. Sum them before comparing inventory, unlike
// ordinary supply lists where repeated holdings can satisfy several floors.
internal sealed class ExchangePlan
{
    internal readonly List<ExchangeOffer> Orders=[];
    internal readonly Dictionary<uint,int> Costs=[];
    internal readonly Dictionary<uint,string> Skipped=[];
    internal bool CanSplit {get;private set;}

    // The catalogue can still quote an item already owned. The other half
    // of a bundle must pass exactly the same checks as the multi-goal plan.
    internal static (ExchangeOffer? Offer,string Reason) Quote(uint id,
        Func<uint,IReadOnlyList<ExchangeOffer>> lookup,Func<uint,ExhibitState> state)
    {
        var one=Build([id],lookup,x=>x==id?ExhibitState.Unknown:state(x),false,false);
        return (one.Orders.FirstOrDefault(),one.Skipped.GetValueOrDefault(id)??"");
    }

    internal static ExchangePlan Build(IEnumerable<uint> targets,Func<uint,IReadOnlyList<ExchangeOffer>> lookup,
        Func<uint,ExhibitState> state,bool history,bool separate)
    {
        var plan=new ExchangePlan();
        var remaining=new SortedSet<uint>(targets);
        foreach(uint id in remaining.ToArray())
        {
            string? why=state(id) switch
            {
                ExhibitState.Located=>"已有原件",
                ExhibitState.Cached=>"缓存有记录，待核对",
                ExhibitState.History when history=>"历史已收集",
                _=>null
            };
            if(why==null)continue;
            plan.Skipped[id]=why;
            remaining.Remove(id);
        }

        var covered=new HashSet<uint>();
        foreach(uint id in remaining)
        {
            if(covered.Contains(id))continue;
            var offers=lookup(id);
            if(offers.Count==0){plan.Skipped[id]="未核实兑换途径，仅追踪";continue;}
            uint token=offers[0].Token;
            if(offers.Any(x=>x.Token!=token)){plan.Skipped[id]="多种代币，需核对方案";continue;}
            // Indexed offers have either one weapon or a matching sword and shield.
            // Never suggest another set if a part is already present in storage.
            var single=offers.Where(x=>x.Rewards.Length==1).MinBy(x=>x.Cost);
            var pair=offers.Where(x=>x.Rewards.Length==2 && x.Rewards.All(r=>
                !covered.Contains(r) && state(r) is not (ExhibitState.Located or ExhibitState.Cached)))
                .MinBy(x=>x.Cost);
            ExchangeOffer? chosen=single;
            if(pair!=null)
            {
                uint other=pair.Rewards.First(r=>r!=id);
                bool wantBoth=remaining.Contains(other);
                var otherSingle=wantBoth?lookup(other).Where(x=>x.Token==token && x.Rewards.Length==1).MinBy(x=>x.Cost):null;
                bool canSplit=single!=null && otherSingle!=null;
                plan.CanSplit|=canSplit;
                if(single==null || wantBoth && !canSplit ||
                   canSplit && !separate && pair.Cost<=single.Cost+otherSingle!.Cost)chosen=pair;
            }
            if(chosen==null){plan.Skipped[id]="剑盾同换，已有部件需核对";continue;}
            plan.Orders.Add(chosen);
            covered.UnionWith(chosen.Rewards);
            plan.Costs[token]=checked(plan.Costs.GetValueOrDefault(token)+chosen.Cost);
        }
        return plan;
    }
}

internal sealed record ExchangeBalance(uint Token,int Spend,int Keep,int Bag,int Take,int Gap,int Cached,
    bool Incomplete,string Block)
{
    internal int Target=>Spend+Keep;
    internal bool Allowed=>Block=="";
}

// Dresser, equipped items and collection history are never sources of tokens.
internal sealed class ExchangeWallet(StockIndex stock,Options rules,SupplyTree supplies,bool stale,bool missing)
{
    private readonly Dictionary<uint,KitAmount> everyday=rules.KitGoals(excludeExchange:true);
    private readonly Dictionary<uint,(int Bag,int Remote,int Cached,int Keep,string Block)> balances=[];

    internal ExchangeBalance Read(uint token,int spend)
    {
        if(!balances.TryGetValue(token,out var b))
        {
            var rule=rules.Rules.GetValueOrDefault(token);
            int bag=0,remote=0,cached=0;
            foreach(var row in stock.Find(token))
            {
                if(!row.Included || row.Item.Locked || row.Item.Hq)continue;
                if(stale || row.Store.Cached)cached+=row.Item.Count;
                else if(row.Store.Key=="bag")bag+=row.Item.Count;
                else remote+=row.Item.Count;
            }
            int keep=rule is {Amount:0}?rules.ExchangeOriginalBag(token,bag):rule?.Amount??0;
            keep=Math.Max(keep,rules.StockBands.GetValueOrDefault(token)?.Low??0);
            keep=Math.Max(keep,everyday.GetValueOrDefault(token)?.Total??0);
            keep=Math.Max(keep,supplies.Needs.GetValueOrDefault(token));
            string block=rules.NoBag.Contains(token)?"不放入背包":!rules.CanRefill(token)?"禁止补货":
                rules.ProtectedGear.Contains(token)?"物品已保护":rule?.Quality==Quality.HqOnly?"只要 HQ":
                stale?"库存待刷新":"";
            balances[token]=b=(bag,remote,cached,keep,block);
        }
        int need=Math.Max(0,checked(spend+b.Keep)-b.Bag);
        int take=b.Block==""?Math.Min(need,b.Remote):0;
        return new(token,spend,b.Keep,b.Bag,take,need-take,b.Cached,missing || stale || b.Cached>0,b.Block);
    }
}
