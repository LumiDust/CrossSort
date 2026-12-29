namespace CrossSort;

// A read-only rehearsal and the live pickup share these grade-specific limits.
internal sealed class KitApproval
{
    internal readonly Dictionary<(uint Id,bool Hq),int> Take=[];
    private readonly Dictionary<(uint Id,bool Hq),int> confirmed=[];
    internal readonly Dictionary<(uint Id,bool Hq),int> Minimum=[];
    internal readonly Dictionary<uint,int> Crafts=[],Gather=[],GatherAmount=[];
    internal HashSet<string> Scope=[];
    internal int Reserve;
    internal void Confirm(IEnumerable<Transfer> moves)
    {
        foreach(var m in moves)
        {
            var key=(m.Item.Id,m.Item.Hq);
            int delta=StockEvent.Delta(m.From.Key,m.To.Key,m.Item.Count);
            // Keep the full temporary stack charged until its surplus is verified
            // back in storage. A deposit alone never creates pickup authorization.
            if(delta!=0 && Take.ContainsKey(key))
                confirmed[key]=Math.Max(0,confirmed.GetValueOrDefault(key)+delta);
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
            if(count>Take.GetValueOrDefault(key)-confirmed.GetValueOrDefault(key) ||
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
    internal Dictionary<(uint Id,bool Hq),Guid[]> TripMembers()=>
        (from kit in Kits.Where(Enabled)
         from item in kit.Items
         from hq in new[]{false,true}
         where item.Value.Includes(hq)
         group kit.Id by (item.Key,hq)).ToDictionary(g=>g.Key,g=>g.ToArray());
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
    public int Taken {get;init;}
    public bool Mixed {get;init;}
    internal int Available(int live)=>Mixed || live>Last?0:Math.Max(0,Math.Min(Remaining,live-Before));
    internal KitReceipt Observe(int live)=>this with{Last=live,Remaining=Available(live),Mixed=Mixed || live>Last};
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

    private void TrackTrip(TransferRun job,List<StockEvent> confirmed,DateTime now)
    {
        if(job.Metrics.TripLists is not {} lists)return;
        var run=job.Metrics.TripRun;
        foreach(var group in confirmed.GroupBy(e=>(e.Id,e.Hq)))
        {
            var (id,hq)=group.Key;
            if(!lists.TryGetValue(group.Key,out var member))continue;
            var balance=job.Metrics.TripBalance;
            int prior=balance.GetValueOrDefault(group.Key);
            int net=balance[group.Key]=prior+group.Sum(e=>e.BagChange);
            int actual=Count(job.Expected["bag"],id,hq);
            var old=Receipts.FindLast(r=>r.Id==id && r.Hq==hq);
            if(net<=0)
            {
                if(old?.Run==run)Receipts.Remove(old);
                continue;
            }
            int took=net-Math.Max(0,prior);
            if(took<=0)
            {
                if(old?.Run==run)Receipts[Receipts.IndexOf(old)]=old.Observe(actual) with {Taken=net};
                continue;
            }
            // Retire memberships as a unit. Replacing the newest item later
            // must not resurrect an older trip for that list.
            for(int i=Receipts.Count-1;i>=0;i--)
            {
                var previous=Receipts[i];
                if(previous.Run==run || !previous.Lists.Any(member.Contains))continue;
                var left=previous.Lists.Except(member).ToArray();
                if(left.Length==0)Receipts.RemoveAt(i);
                else Receipts[i]=previous with{Lists=left};
            }
            int baseline=actual-took,cap=took;
            if(old?.Run==run)
            {
                cap+=old.Available(baseline);
                baseline=Math.Max(old.Before,actual-cap);
            }
            // A shared receipt may have just been replaced by a copy with
            // fewer list IDs. Retire the grade, not the previous object.
            if(old!=null)Receipts.RemoveAll(r=>r.Id==id && r.Hq==hq);
            Receipts.Add(new(run,id,hq,baseline,cap,actual,now,member)
                {Taken=net});
        }
        if(Receipts.Count>1200)Receipts.RemoveRange(0,Receipts.Count-1200);
    }

    internal Guid LatestTrip(Guid list)=>Receipts.LastOrDefault(r=>r.Lists.Contains(list))?.Run??Guid.Empty;

    internal KitReceipt[] TripItems(SupplyKit kit,Options? together=null)
    {
        var run=LatestTrip(kit.Id);
        if(run==Guid.Empty)return [];
        var lists=new Dictionary<Guid,SupplyKit>{{kit.Id,kit}};
        if(together!=null)
            foreach(var k in together.Kits)
                if(!together.Enabled(k) && LatestTrip(k.Id)==run)lists[k.Id]=k;
        return Receipts.Where(r=>r.Run==run && r.Lists.Any(id=>lists.TryGetValue(id,out var k) &&
            k.Items.TryGetValue(r.Id,out var q) && q.Includes(r.Hq))).ToArray();
    }

    internal static QuickGoal? ReturnGoal(IEnumerable<KitReceipt> rows,Stack?[] bag)
    {
        Dictionary<(uint,bool),ReturnLimit> caps=[];
        Dictionary<uint,KitAmount> grades=[];
        Guid run=Guid.Empty;
        foreach(var r in rows)
        {
            if(run!=Guid.Empty && run!=r.Run)return null;
            run=r.Run;
            int n=Count(bag,r.Id,r.Hq);
            int max=r.Available(n);
            if(max==0)continue;
            caps[(r.Id,r.Hq)]=new(n-max,n);
            var grade=r.Hq?new KitAmount(1,1,0):new KitAmount(1,0,1);
            grades[r.Id]=grades.TryGetValue(r.Id,out var existing)?existing.Union(grade):grade;
        }
        return caps.Count==0?null:new(Returns:grades){Limits=caps,ReceiptRun=run};
    }

    internal QuickGoal? ReturnGoal(SupplyKit kit,Stack?[] bag)=>ReturnGoal(TripItems(kit),bag);

    internal bool CanReturn(QuickGoal goal,Stack?[] bag)
    {
        if(goal.Limits==null || goal.ReceiptRun==Guid.Empty)return false;
        foreach(var ((id,hq),cap) in goal.Limits)
        {
            int n=Count(bag,id,hq);
            var receipt=Receipts.Find(r=>r.Run==goal.ReceiptRun && r.Id==id && r.Hq==hq);
            if(receipt==null || receipt.Mixed || n>cap.Ceiling || n>receipt.Last ||
                receipt.Available(n)<n-cap.Keep)return false;
        }
        return true;
    }
}

internal sealed record ReturnRow(KitReceipt Receipt,int Current,int Amount,string Reason)
{
    internal (uint,bool) Key=>(Receipt.Id,Receipt.Hq);
}

internal sealed class TripReturnDraft
{
    private readonly ReturnRow[] togetherRows;
    private readonly Dictionary<(uint,bool),int> individual=[];
    private readonly Dictionary<uint,int> shared=[];
    internal IReadOnlyList<ReturnRow> Rows {get;private set;}=[];
    internal IReadOnlySet<(uint,bool)> Selected {get;private set;}=new HashSet<(uint,bool)>();
    internal readonly Guid Run;
    internal readonly bool HasOthers;
    internal readonly int Revision;
    internal readonly Stack?[] Bag;
    internal TripReturnDraft(InventoryJournal journal,SupplyKit kit,Options settings,Stack?[] bag,SupplyTree supplies,bool together)
    {
        Bag=bag.ToArray();
        Revision=journal.Revision;
        Run=journal.LatestTrip(kit.Id);
        var single=journal.TripItems(kit);
        var batch=journal.TripItems(kit,settings);
        HasOthers=batch.Length>single.Length;
        var items=together?batch:single;
        // Protect the unchecked quality first. Simulate all, HQ only and NQ
        // only once per snapshot with the same retention calculation as execution.
        Dictionary<(uint,bool),int> Preview(IEnumerable<KitReceipt> selection)
        {
            var goal=InventoryJournal.ReturnGoal(selection,bag);
            if(goal==null || supplies.Error!="")return [];
            var amounts=QuickStorage.ProtectedAmounts(bag,settings,[],supplies,goal,out _);
            return bag.Select((x,i)=>(x,i)).Where(p=>amounts[p.i]>0)
                .GroupBy(p=>(p.x!.Id,p.x.Hq)).ToDictionary(g=>g.Key,g=>g.Sum(p=>amounts[p.i]));
        }
        var amounts=Preview(items);
        togetherRows=items.Select(r=>
        {
            int n=bag.OfType<Stack>().Where(x=>x.Id==r.Id && x.Hq==r.Hq).Sum(x=>x.Count);
            int can=amounts.GetValueOrDefault((r.Id,r.Hq));
            var reason=r.Mixed || n>r.Last?"同品质新增":r.Available(n)==0?"无剩余":
                supplies.Error!=""?"备料未核实":can<r.Available(n)?"规则保留":"";
            return new ReturnRow(r,n,can,reason);
        }).ToArray();
        foreach(var pair in togetherRows.GroupBy(r=>r.Receipt.Id).Where(g=>g.Count()==2))
            shared[pair.Key]=pair.Sum(r=>r.Amount);
        if(shared.Count!=0)
            foreach(var grade in items.Where(r=>shared.ContainsKey(r.Id)).GroupBy(r=>r.Hq))
                foreach(var entry in Preview(grade))individual[entry.Key]=entry.Value;
        SelectAll();
    }

    internal void SelectAll()=>Select(togetherRows.Select(r=>r.Key));

    internal void Select(IEnumerable<(uint,bool)> keys)
    {
        var selected=keys.ToHashSet();
        Rows=togetherRows.Select(r=>
        {
            var (id,hq)=r.Key;
            if(!shared.TryGetValue(id,out int total) || r.Receipt.Available(r.Current)==0)return r;
            var other=(id,!hq);
            if(selected.Contains(r.Key) && selected.Contains(other))return r;
            int can=individual.GetValueOrDefault(r.Key);
            if(selected.Contains(other))can=Math.Min(can,Math.Max(0,total-individual.GetValueOrDefault(other)));
            return can==r.Amount?r:r with {Amount=can,Reason=can<r.Receipt.Available(r.Current)?"规则保留":""};
        }).ToArray();
        Selected=Rows.Where(r=>r.Amount>0 && selected.Contains(r.Key)).Select(r=>r.Key).ToHashSet();
    }

    internal QuickGoal? SelectedGoal()
    {
        var rows=Rows.Where(x=>x.Amount>0 && Selected.Contains(x.Key)).ToArray();
        var goal=InventoryJournal.ReturnGoal(rows.Select(x=>x.Receipt),Bag);
        return goal==null?null:goal with {Limits=rows.ToDictionary(r=>r.Key,r=>new ReturnLimit(r.Current-r.Amount,r.Current))};
    }
}

internal sealed record ReturnLimit(int Keep,int Ceiling)
{
    internal static void Apply(IReadOnlyDictionary<(uint,bool),ReturnLimit> limits,Stack?[] bag,int[] amounts,IEnumerable<int> unlocked)
    {
        foreach(var group in unlocked.GroupBy(i=>(bag[i]!.Id,bag[i]!.Hq)))
        {
            int n=bag.OfType<Stack>().Where(x=>(x.Id,x.Hq)==group.Key).Sum(x=>x.Count);
            int left=limits.TryGetValue(group.Key,out var limit) && n<=limit.Ceiling?Math.Max(0,n-limit.Keep):0;
            foreach(int i in group.OrderBy(i=>bag[i]!.Count))
            {
                amounts[i]=Math.Min(left,amounts[i]);
                left-=amounts[i];
            }
        }
    }
}
