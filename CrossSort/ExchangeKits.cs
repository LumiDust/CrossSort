namespace CrossSort;

public sealed partial class Options
{
    public Guid ExchangeKitId {get;set;}
    // Keep the last imported value even after the player deletes a row.
    // Otherwise the next import would treat that row as a new item.
    public Dictionary<uint,int> ExchangeKitBaseline {get;set;}=[];
    // A zero carry rule keeps what the player had before starting this goal.
    // Subsequent withdrawals for this kit must not raise the next target.
    public Dictionary<uint,int> ExchangeKitReserve {get;set;}=[];

    internal int ExchangeOriginalBag(uint id,int bag)=>
        LinkedExchangeKit() is {} kit && IsExchangeKitRow(kit,id) &&
        ExchangeKitReserve?.TryGetValue(id,out int original)==true &&
        original>=0 && original<ExchangeKitBaseline[id]?original:bag;

    internal bool IsExchangeKitRow(SupplyKit kit,uint id)=>
        ExchangeKitId!=Guid.Empty && kit.Id==ExchangeKitId &&
        ExchangeKitBaseline?.TryGetValue(id,out var n)==true && n is >0 and <=999999 &&
        kit.Items.GetValueOrDefault(id) is {Hq:0,Nq:0} item && item.Total==n;

    internal SupplyKit? LinkedExchangeKit()=>ExchangeKitId==Guid.Empty?null:Kits.Find(k=>k.Id==ExchangeKitId);
}

internal enum ExchangeKitChange { Add, Update, Remove, Same, Edited, Deleted, Blocked }

internal sealed record ExchangeKitRow(uint Id,KitAmount? Before,int? Target,int? Baseline,ExchangeKitChange Change)
{
    internal bool Editable=>Change is ExchangeKitChange.Add or ExchangeKitChange.Update or ExchangeKitChange.Remove;
}

// Targets are final backpack totals, including other reservations. Never add
// the old kit or subtract current inventory here. Refill handles that later.
internal sealed class ExchangeKitReview
{
    private readonly Options source;
    private readonly ulong owner;
    private readonly Guid link;
    private readonly Dictionary<uint,int> requested;
    internal readonly SupplyKit? Kit;
    internal readonly string Name;
    internal readonly bool Enabled;
    internal readonly ExchangeKitRow[] Rows;
    internal readonly HashSet<uint> Selected;
    internal bool Recreate=>Kit==null && link!=Guid.Empty;

    internal ExchangeKitReview(Options rules,ulong character,IReadOnlyDictionary<uint,int> targets,Func<uint,bool> allowed)
    {
        source=rules;owner=character;link=rules.ExchangeKitId;
        requested=new(targets);
        Kit=rules.LinkedExchangeKit();
        Enabled=Kit!=null && rules.Enabled(Kit);
        Name=Kit?.Name??"收藏兑换备料";
        if(Kit==null)
            for(int i=2;rules.Kits.Any(k=>k.Name==Name);i++)Name="收藏兑换备料 "+i;
        var baseline=Kit==null?null:rules.ExchangeKitBaseline;
        ExchangeKitRow Read(uint id)
        {
            int? goal=requested.TryGetValue(id,out int total)?total:null;
            int? last=baseline?.TryGetValue(id,out int saved)==true?saved:null;
            var item=Kit?.Items.GetValueOrDefault(id);
            ExchangeKitChange change;
            if(id is <=19 or >=1000000 || goal is <=0 or >999999 || !rules.CanRefill(id) ||
               rules.Rules.GetValueOrDefault(id)?.Quality==Quality.HqOnly ||
               rules.ProtectedGear.Contains(id) || !allowed(id))change=ExchangeKitChange.Blocked;
            else if(item==null)change=last.HasValue?ExchangeKitChange.Deleted:ExchangeKitChange.Add;
            else if(!rules.IsExchangeKitRow(Kit!,id))change=ExchangeKitChange.Edited;
            else if(goal==null)change=ExchangeKitChange.Remove;
            else change=goal==last?ExchangeKitChange.Same:ExchangeKitChange.Update;
            return new(id,item,goal,last,change);
        }
        var ids=requested.Keys.AsEnumerable();
        if(baseline!=null)ids=ids.Union(baseline.Keys);
        Rows=ids.Select(Read).OrderBy(r=>r.Change).ThenBy(r=>r.Id).ToArray();
        // A hidden, unavailable or no-longer-needed target never authorizes removal.
        Selected=Rows.Where(r=>r.Change is ExchangeKitChange.Add or ExchangeKitChange.Update)
            .Select(r=>r.Id).ToHashSet();
    }

    internal bool Matches(Options rules,ulong character,IReadOnlyDictionary<uint,int> targets)=>
        owner!=0 && owner==character && source==rules && link==rules.ExchangeKitId &&
        Kit==rules.LinkedExchangeKit() && requested.Count==targets.Count &&
        requested.All(p=>targets.TryGetValue(p.Key,out var n) && n==p.Value);

    internal SupplyKit? Apply(Options rules,ulong character,IReadOnlyDictionary<uint,int> targets,Func<uint,bool> allowed,
        Func<uint,int>? bagBefore=null)
    {
        if(Selected.Count==0 || !Matches(rules,character,targets))return null;
        var current=new ExchangeKitReview(rules,character,targets,allowed);
        if(Name!=current.Name || Enabled!=current.Enabled || !Rows.SequenceEqual(current.Rows))return null;
        var changes=Rows.Where(r=>r.Editable && Selected.Contains(r.Id)).ToArray();
        if(changes.Length!=Selected.Count)return null;
        var kit=Kit??new SupplyKit{Name=Name};
        var baseline=Kit!=null && rules.ExchangeKitBaseline!=null
            ?new Dictionary<uint,int>(rules.ExchangeKitBaseline):new();
        var reserve=Kit!=null && rules.ExchangeKitReserve!=null
            ?new Dictionary<uint,int>(rules.ExchangeKitReserve):new();
        foreach(var row in changes)
        {
            // Also capture the initial bag for fixed amounts. Switching to
            // keep-all need not change the target, so it may not be reviewed again.
            if(row.Target!=null && bagBefore!=null)
            {
                reserve[row.Id]=rules.ExchangeOriginalBag(row.Id,bagBefore(row.Id));
            }
            else if(row.Target!=null && rules.Rules.GetValueOrDefault(row.Id) is {Amount:0})return null;
            else reserve.Remove(row.Id);
        }
        foreach(var row in changes)
        {
            if(row.Target is {} n)
            {
                kit.Items[row.Id]=new(n);
                baseline[row.Id]=n;
            }
            else
            {
                kit.Items.Remove(row.Id);
                baseline.Remove(row.Id);
            }
        }
        if(Kit==null)rules.Kits.Add(kit);
        rules.ExchangeKitId=kit.Id;
        rules.ExchangeKitBaseline=baseline;
        rules.ExchangeKitReserve=reserve;
        return kit;
    }
}
