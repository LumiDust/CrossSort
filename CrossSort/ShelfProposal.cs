namespace CrossSort;

// Apply edits to an isolated policy. Rebuilding can replace every inferred
// route without interpreting last time's suggestions as the player's wishes.
internal sealed class ShelfProposal
{
    internal readonly Dictionary<int,string> Picks=[];
    internal readonly HashSet<(int Group,string Key)> Excluded=[];
    internal Options Rules {get;private set;}=null!;
    internal ShelfAnalysis Report {get;private set;}=null!;
    internal int[] Groups {get;private set;}=[];
    // Keep the offered destinations stable while the forecast changes. A box
    // approves this exact pair, not a different target on a later analysis.
    private readonly Dictionary<int,string> offers=[];
    private HashSet<(int Group,string Key)>? selected;
    private bool selectionChanged;
    internal bool NeedsAnalysis {get;private set;}=true;
    internal bool Pending=>NeedsAnalysis || selectionChanged;
    internal int AutomaticCount=>offers.Count;
    internal int SelectedCount=>offers.Keys.Count(Checked);
    private readonly Dictionary<string,List<int>> orders=[];
    internal int ManualCount=>Picks.Keys.Union(Excluded.Select(x=>x.Group)).Count()+orders.Count;
    internal void Reorder(string key,List<int> order)
    {
        orders[key]=order;NeedsAnalysis=true;
    }
    internal bool CanApply=>!Pending && Report.Forecast && (SelectedCount>0 || ManualCount>0);
    internal bool Suggested(int id)=>offers.ContainsKey(id);
    internal string Target(int id)=>offers.TryGetValue(id,out var key)?key:Rules.PrimaryOf(id);
    internal bool Checked(int id)=>offers.TryGetValue(id,out var key) && selected?.Contains((id,key))==true;
    internal void Check(int id,bool value)
    {
        if(selected==null || !offers.TryGetValue(id,out var key))return;
        selectionChanged|=value?selected.Add((id,key)):selected.Remove((id,key));
    }
    internal void CheckAll(bool value,string? store=null)
    {
        foreach(var (id,key) in offers)
            if(store==null || store==key)Check(id,value);
    }
    internal void Place(int id,string key)
    {
        Excluded.Remove((id,key));
        Picks[id]=key;NeedsAnalysis=true;
    }
    internal void Remove(int id,string key)
    {
        if(Picks.GetValueOrDefault(id)==key)Picks.Remove(id);
        Excluded.Add((id,key));NeedsAnalysis=true;
    }
    internal void Forget(int id)
    {
        Picks.Remove(id);Excluded.RemoveWhere(x=>x.Group==id);NeedsAnalysis=true;
    }
    internal void ManualEdits(Options o)
    {
        foreach(var (key,order) in orders)o.SetLocalRows(key,order);
        foreach(var (id,key) in Excluded)
            if(o.Classes.ContainsKey(id))o.RemoveFromStore(id,key);
        foreach(var (id,key) in Picks.OrderBy(p=>o.Depth(p.Key)))
            if(o.Classes.ContainsKey(id))o.AssignDepot(id,key);
    }

    private void WriteChoices(Options o)
    {
        ManualEdits(o);
        foreach(var (id,key) in offers.Where(p=>Checked(p.Key)).OrderByDescending(p=>o.Depth(p.Key)))
        {
            bool follow=o.RecommendedRoutes.GetValueOrDefault(id,o.Classes[id].FollowParent);
            o.AssignDepot(id,key);
            o.RecommendedRoutes[id]=follow;
        }
    }

    internal void Recalculate(Options saved,List<Store> scope,Func<Options,Plan> allocate,Func<uint,ItemFacts>? facts=null)
    {
        // Overlay only checked offers on the saved policy. Declining an offer
        // never clears an old recommendation or creates a store exclusion.
        var next=SortingPresets.Copy(saved);
        WriteChoices(next);
        Rules=next;
        Report=new(next,allocate(next),scope,true,facts);
        selectionChanged=false;
    }

    internal void Analyze(Options saved,List<Store> scope,Func<Options,Plan> allocate,Func<uint,ItemFacts>? facts=null)
    {
        var o=SortingPresets.Copy(saved);
        o.ClearRecommendations();
        ManualEdits(o);

        // Count the actual first-pass layout, including bag protections,
        // single-item exceptions, usable vacancies and restricted stores.
        var baseline=new ShelfAnalysis(o,allocate(o),scope,true,facts);
        var layout=new ShelfLayout(o,scope);
        var options=baseline.Shelves.Where(s=>s.Key!="bag" && !o.Strict.Contains(s.Key)).ToArray();
        var seeds=new Dictionary<int,string>();
        bool Eligible(int id)=>o.Classes.ContainsKey(id) && o.Active(id) &&
            o.PrimaryOf(id)=="auto" && !Picks.ContainsKey(id);
        foreach(var offer in baseline.Offers)
            if(Eligible(offer.Group))seeds[offer.Group]=offer.Targets[0];

        // Give each purpose a home even when there is no stock today.
        // Specific recommendations can split off from that purpose.
        var purposes=o.Priority.Where(i=>i is >=1 and <=26 or >=1000)
            .Concat(baseline.Shelves.Where(s=>s.Key!="bag").SelectMany(s=>s.Rows.Select(r=>r.Group))).Distinct();
        foreach(int id in purposes)
        {
            if(!Eligible(id) || seeds.ContainsKey(id))continue;
            var preferred=layout.Preferred(id);
            int Held(ShelfAnalysis.Shelf s)=>s.Rows.FirstOrDefault(r=>r.Group==id)?.Slots??0;
            var target=baseline.Shelves.Where(s=>s.Key!="bag" && !o.Avoids(id,s.Key) &&
                (options.Contains(s) || ShelfLayout.UnassignedStrict(o,s.Key) && Held(s)>0))
                .OrderByDescending(Held).ThenByDescending(s=>s.Key==preferred)
                .ThenBy(s=>s.Key=="bird").ThenByDescending(s=>s.Capacity-s.After).FirstOrDefault();
            if(target!=null)seeds[id]=target.Key;
        }
        offers.Clear();
        foreach(var (id,key) in seeds)
            if(Eligible(id) && !o.Avoids(id,key))offers[id]=key;
        if(selected==null)selected=offers.Select(p=>(p.Key,p.Value)).ToHashSet();
        else selected.RemoveWhere(p=>offers.GetValueOrDefault(p.Group)!=p.Key);
        Recalculate(saved,scope,allocate,facts);
        // A dedicated store may have retained unrelated stock. Giving it
        // its first route can evict more items than will fit elsewhere.
        if(!Report.Forecast && baseline.Forecast && SelectedCount==AutomaticCount)
        {
            foreach(var (id,key) in offers.ToArray())
                if(o.Strict.Contains(key)){offers.Remove(id);selected.Remove((id,key));}
            Recalculate(saved,scope,allocate,facts);
        }
        // Preserve row order on checkbox changes so the next click stays put.
        var used=Report.Shelves.SelectMany(s=>s.Rows.Select(r=>(s.Key,r.Group,r.Slots)))
            .ToDictionary(r=>(r.Key,r.Group),r=>r.Slots);
        Groups=o.Priority.Where(id=>Suggested(id) || o.RouteOwner(id)==id && o.Active(id) && o.PrimaryOf(id)!="auto")
            .OrderBy(Suggested).ThenByDescending(id=>used.GetValueOrDefault((Target(id),id))).ToArray();
        NeedsAnalysis=false;
    }
    internal void Apply(Options target)
    {
        if(!CanApply)throw new InvalidOperationException("请先生成可用的分配方案。");
        WriteChoices(target);
        target.PendingLayout=false;
        NeedsAnalysis=true;
    }
}
