namespace CrossSort;

// A read-only rehearsal and the live pickup share these grade-specific limits.
internal sealed class KitApproval
{
    internal readonly Dictionary<(uint Id,bool Hq),int> Take=[];
    internal readonly Dictionary<(uint Id,bool Hq),int> Minimum=[];
    internal readonly Dictionary<uint,int> Crafts=[],Gather=[],GatherAmount=[];
    internal HashSet<string> Scope=[];
    internal int Reserve;
    internal void Confirm(IEnumerable<Transfer> moves)
    {
        foreach(var m in moves.Where(m=>m.To.Key=="bag" && m.From.Key!="bag"))
        {
            var key=(m.Item.Id,m.Item.Hq);
            if(Take.TryGetValue(key,out var left))Take[key]=Math.Max(0,left-m.Item.Count);
        }
    }
    internal void Include(List<Store> stores,Plan plan)
    {
        var before=stores.Single(s=>s.Key=="bag").Slots;
        var after=plan.Result["bag"];
        foreach(var g in after.OfType<Stack>().GroupBy(x=>(x.Id,x.Hq)))
        {
            int n=before.OfType<Stack>().Where(x=>x.Id==g.Key.Id && x.Hq==g.Key.Hq).Sum(x=>x.Count);
            int delta=g.Sum(x=>x.Count)-n;
            if(delta>0){Take[g.Key]=delta;Minimum[g.Key]=n;}
        }
    }
    internal bool Allows(List<Store> scope,Dictionary<(uint Id,bool Hq),int> requests)
    {
        if(scope.Any(s=>!Scope.Contains(s.Key)))return false;
        var bag=scope.Single(s=>s.Key=="bag").Slots;
        foreach(var (key,count) in requests)
            if(count>Take.GetValueOrDefault(key) ||
               bag.OfType<Stack>().Where(x=>x.Id==key.Id && x.Hq==key.Hq).Sum(x=>x.Count)<Minimum.GetValueOrDefault(key))
                return false;
        return true;
    }
    internal void Check(SupplyTree tree,Dictionary<uint,int>? gather=null,StockIndex? stock=null)
    {
        if(tree.Crafts.Any(p=>p.Value>0 && p.Value>Crafts.GetValueOrDefault(tree.Formulas[p.Key].Id)) ||
           gather!=null && gather.Any(p=>p.Value>Gather.GetValueOrDefault(p.Key) || stock==null ||
               p.Value-stock.Stock(p.Key)>GatherAmount.GetValueOrDefault(p.Key)))
            throw new InvalidOperationException("制作配方、次数或补采目标已增加，请重新试算。");
    }
}

// An overlay stores references, never copies quantities or changes manual checkmarks.
public sealed class KitProfile
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Name {get;set;}="";
    public HashSet<Guid> Lists {get;set;}=[];
    public bool Food {get;set;}
    public int Space {get;set;}
}

public sealed partial class Options
{
    public List<KitProfile> Profiles {get;set;}=[];
    public Guid ActiveProfile {get;set;}
    internal KitProfile? Trip=>Profiles.FirstOrDefault(p=>p.Id==ActiveProfile && Complete(p));
    internal bool Complete(KitProfile p)=>(p.Food || p.Lists.Count>0) && p.Lists.All(id=>Kits.Any(k=>k.Id==id));
    internal bool Enabled(SupplyKit k)=>k.Active || Trip?.Lists.Contains(k.Id)==true;
    internal Dictionary<uint,Guid[]> TripMembers()=>Kits.Where(Enabled)
        .SelectMany(k=>k.Items.Keys.Select(id=>(Id:id,Kit:k.Id)))
        .GroupBy(x=>x.Id).ToDictionary(g=>g.Key,g=>g.Select(x=>x.Kit).ToArray());
    internal bool UseFood=>FoodKitActive || Trip?.Food==true;
    internal void NormalizeProfiles()
    {
        HashSet<Guid> seen=[];
        foreach(var k in Kits)if(k.Id==Guid.Empty || !seen.Add(k.Id))k.Id=Guid.NewGuid();
        Profiles??=[];
        Profiles.RemoveAll(p=>p==null || p.Id==Guid.Empty || !seen.Add(p.Id) || p.Lists==null);
        foreach(var p in Profiles)
        {
            p.Space=Math.Clamp(p.Space,0,140);
            if(string.IsNullOrWhiteSpace(p.Name))p.Name="清单组合";
        }
        if(Trip==null)ActiveProfile=Guid.Empty;
    }
}

internal sealed record KitReceipt(Guid Run,uint Id,bool Hq,int Before,int Remaining,int Last,DateTime At,Guid[] Lists)
{
    internal int Available(int live)=>live>Last?0:Math.Max(0,Math.Min(Remaining,live-Before));
    internal KitReceipt Observe(int live)=>this with{Last=live,Remaining=Available(live)};
}

internal sealed partial class InventoryJournal
{
    // The newest confirmed pickup of a grade owns its return allowance.
    // An unrelated increase invalidates it, even if later consumption hides that increase.
    public List<KitReceipt> Receipts {get;set;}=[];
    private void ObserveReceipts(Dictionary<(uint,bool),StockObservation> counts)
    {
        for(int i=0;i<Receipts.Count;i++)
        {
            var r=Receipts[i];
            int n=counts.GetValueOrDefault((r.Id,r.Hq))?.Count??0;
            if(n!=r.Last)Receipts[i]=r.Observe(n);
        }
    }
    private static int Count(Stack?[] slots,uint id,bool hq)=>slots.OfType<Stack>()
        .Where(x=>x.Id==id && x.Hq==hq).Sum(x=>x.Count);

    private void TrackTrip(TransferRun job,int number,DateTime now)
    {
        if(job.Metrics.TripLists is not {} lists)return;
        var run=job.Metrics.TripRun;
        foreach(var group in job.Current.Moves.Skip(job.Index).Take(number)
            .Where(m=>m.From.Key!="bag" && m.To.Key=="bag").GroupBy(m=>(m.Item.Id,m.Item.Hq)))
        {
            var (id,hq)=group.Key;
            if(!lists.TryGetValue(id,out var member))continue;
            int actual=Count(job.Expected["bag"],id,hq);
            int took=group.Sum(m=>m.Item.Count);
            var old=Receipts.Find(r=>r.Id==id && r.Hq==hq);
            int baseline=actual-took,cap=took;
            if(old?.Run==run)
            {
                cap+=old.Available(baseline);
                baseline=Math.Max(old.Before,actual-cap);
            }
            if(old!=null)Receipts.Remove(old);
            Receipts.Add(new(run,id,hq,baseline,cap,actual,now,member));
        }
        if(Receipts.Count>1200)Receipts.RemoveRange(0,Receipts.Count-1200);
    }

    internal QuickGoal? ReturnGoal(SupplyKit kit,Stack?[] bag)
    {
        var valid=Receipts.Where(r=>r.Lists.Contains(kit.Id) &&
            kit.Items.TryGetValue(r.Id,out var q) && q.Includes(r.Hq)).ToList();
        if(valid.Count==0)return null;
        var last=valid[^1].Run;
        Dictionary<(uint,bool),ReturnLimit> caps=[];
        foreach(var r in valid.Where(r=>r.Run==last))
        {
            int n=Count(bag,r.Id,r.Hq);
            int max=r.Available(n);
            if(max>0)caps[(r.Id,r.Hq)]=new(n-max,n);
        }
        if(caps.Count==0)return null;
        return new(Returns:new Dictionary<uint,KitAmount>(kit.Items)){Limits=caps};
    }
}

internal sealed record ReturnLimit(int Keep,int Ceiling)
{
    internal static void Apply(IReadOnlyDictionary<(uint,bool),ReturnLimit> limits,Stack?[] bag,int[] amounts)
    {
        foreach(var group in Enumerable.Range(0,bag.Length).Where(i=>bag[i]!=null)
            .GroupBy(i=>(bag[i]!.Id,bag[i]!.Hq)))
        {
            int n=group.Sum(i=>bag[i]!.Count);
            int left=limits.TryGetValue(group.Key,out var limit) && n<=limit.Ceiling?Math.Max(0,n-limit.Keep):0;
            foreach(int i in group.OrderBy(i=>bag[i]!.Count))
            {
                amounts[i]=Math.Min(left,amounts[i]);
                left-=amounts[i];
            }
        }
    }
}
