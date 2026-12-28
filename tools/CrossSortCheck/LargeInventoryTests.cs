using CrossSort;
using Stack=CrossSort.Stack;

internal static class LargeInventoryTests
{
    // Slot numbers in these fixtures are zero-based. Keep the actual capacities
    // independent of the layout constants so a truncated page fails the tests.
    private static string Key(int n)=>n switch{0=>"bag",11=>"bird",_=>(9000000000000000L+n).ToString()};
    private static string Name(uint id)=>id.ToString();
    private static Options Routes()=>new(){UseBird=true,Routes=Enumerable.Range(1,11).ToDictionary(n=>n,Key)};

    private static List<Store> FullScope(int free,bool lockBag=false)
    {
        List<Store> scope=[];
        for(int n=0;n<=11;n++)
        {
            var slots=new Stack?[n is 0 or 11?140:175];
            for(int i=0;i<slots.Length-(n==0?free:0);i++)
                slots[i]=new((uint)((n+1)*1000+i),i%2==1,2,999,n,Locked:n==0 && lockBag);
            scope.Add(new(Key(n),Key(n),slots,default));
        }
        return scope;
    }

    private static Dictionary<string,Stack?[]> Replay(Schedule path)
    {
        var live=Schedule.Copy(path.Before);
        foreach(var visit in path.Visits)
        foreach(var move in visit.Moves)
        {
            if(move.Remote!=null && move.Remote!=visit.Key)throw new Exception("wrong large-inventory visit");
            path.Transit?.Guard(move);
            move.Apply(live);
            path.Transit?.Check(live["bag"]);
        }
        if(path.Goal.Any(p=>!live[p.Key].SequenceEqual(p.Value)))throw new Exception("large-inventory replay mismatch");
        return live;
    }

    private static void Transit(Action<bool,string> test,int retainers,int free,int saddle)
    {
        var scope=FullScope(free);
        scope.RemoveRange(retainers+1,10-retainers);
        scope[^1]=scope[^1] with{Slots=scope[^1].Slots[..saddle]};
        var expected=scope.ToDictionary(s=>s.Key,s=>s.Slots.ToArray());
        void Swap(int a,int i,int b,int j)
        {
            var x=scope[a].Slots;var y=scope[b].Slots;
            (x[i],y[j])=(y[j],x[i]);
        }
        for(int n=1;n<retainers;n+=2)
            for(int slot=168;slot<174;slot++)Swap(n,slot,n+1,slot);
        Swap(1,174,retainers+1,saddle-70);
        Swap(retainers,174,retainers+1,saddle-1);
        var preview=scope.Select(s=>s.Key=="bag"?s:(s with{Cached=true}).ForPreview(x=>x)).ToList();
        var options=Routes();options.TransitOnly=true;
        var plan=Planner.Build(preview,options,Name);
        var path=TransferPlanner.Forecast(preview,plan);
        var live=Replay(path);
        string label=$"Transit {retainers} retainers, {free} free, saddle {saddle}";
        int visitLimit=retainers/2*(free==5?5:3);
        int birdLimit=free==5?2:1;
        test(plan.Warnings.Count==0 && path is {OnDemand:true,Transit:not null,MinimumFree:>=0} && path.MinimumFree<free &&
            path.RetainerVisits<=visitLimit && path.Visits.Count(v=>v.Key=="bird")<=birdLimit &&
            path.Count<=retainers*12+8 &&
            path.Visits.Select(v=>v.Key).ToHashSet().IsSupersetOf(scope.Skip(1).Select(s=>s.Key)) &&
            expected.All(p=>live[p.Key].SequenceEqual(p.Value)),
            $"{label}: restored original layout, visits {path.RetainerVisits}, bird {path.Visits.Count(v=>v.Key=="bird")}, moves {path.Count}");
        if(retainers!=10 || free!=5 || saddle!=140)return;
        var invalid=preview.Select(s=>s.Key=="bird"?s with{Slots=s.Slots[..139]}:s).ToList();
        bool rejected=false;
        try{TransferPlanner.Forecast(invalid,plan);}
        catch(InvalidOperationException e){rejected=e.Message.Contains("缓存不完整");}
        test(rejected,"ten retainers: reject a cached saddle missing the last premium slot");
    }

    private static void MixedTransit(Action<bool,string> test,int retainers,int free,bool hub)
    {
        var scope=FullScope(free).Take(retainers+1).ToList();
        var expected=scope.ToDictionary(s=>s.Key,s=>s.Slots.ToArray());
        for(int i=1;i<=retainers;i++)
        {
            if(hub)
            {
                if(i==retainers)break;
                var a=scope[retainers].Slots;
                var b=scope[i].Slots;
                (a[i],b[0])=(b[0],a[i]);
            }
            else
            {
                for(int j=0;j<3;j++)scope[i].Slots[j]=expected[Key(i%retainers+1)][j];
            }
        }
        var options=Routes();options.TransitOnly=true;
        var plan=Planner.Build(scope,options,Name);
        var path=TransferPlanner.Forecast(scope,plan);
        var live=Replay(path);
        int visitLimit=hub && retainers==10 && free==5?13:retainers+1;
        test(plan.Warnings.Count==0 && path.Transit!=null && path.RetainerVisits<=visitLimit &&
            path.Count<=(hub?(retainers-1)*4:retainers*6) &&
            expected.All(p=>live[p.Key].SequenceEqual(p.Value)),
            $"BENCH {(hub?"hub":"ring")} {retainers} retainers, {free} free: visits {path.RetainerVisits}, moves {path.Count}");
    }

    private static void RestockAndDeposit(Action<bool,string> test)
    {
        var scope=FullScope(6,lockBag:true);
        var options=Routes();
        Cell[] cells=[new(Key(1),174),new(Key(10),174),new("bird",69),new("bird",70),new("bird",105),new("bird",139)];
        var before=scope.ToDictionary(s=>s.Key,s=>s.Slots.ToArray());
        var ingredients=cells.Select(c=>before[c.Key][c.Slot]!).ToArray();
        var batch=new RecipeBatch(new Formula(1,50000,1,ingredients.ToDictionary(x=>x.Id,_=>1)),2);
        var hints=scope.Skip(1).Select(s=>s with{Cached=true}).ToList();
        var wanted=Restock.CheckSources(batch,options,scope[0],hints,new Dictionary<string,Store>(),
            hints.Select(s=>s.Key).ToHashSet());
        test(wanted.SetEquals([Key(1),Key(10),"bird"]),
            "ten retainers: cached material hints select only the first, last and both saddle tabs");

        var pickup=Restock.ForNotebook(scope,options,batch,Name,out var warnings);
        var held=Replay(pickup);
        test(warnings.Count==0 && pickup.RetainerVisits==2 && held.Keys.ToHashSet().SetEquals([..wanted,"bag"]) &&
            ingredients.All(x=>held["bag"].Contains(x)) && cells.All(c=>held[c.Key][c.Slot]==null),
            "ten retainers: pull the exact grades from slot 175 and saddle cells 70, 71, 106 and 140");
        var after=scope.Select(s=>held.TryGetValue(s.Key,out var slots)?s with{Slots=slots}:s).ToList();
        var deposit=Deposits.Build(after,options,Name,[],new Dictionary<Cell,Stack>(),quick:true);
        var path=TransferPlanner.Forecast(after,deposit);
        var restored=Replay(path);
        test(deposit.Warnings.Count==0 && path.Quick && path.RetainerVisits==2 && path.Count==cells.Length &&
            path.Visits.SelectMany(v=>v.Moves).Select(m=>m.To).ToHashSet().SetEquals(cells) &&
            before.All(p=>restored[p.Key].SequenceEqual(p.Value)),
            "ten retainers: quick deposit returns materials to the only free slots including the premium last cell");
    }

    internal static void Run(Action<bool,string> test)
    {
        foreach(int retainers in new[]{4,10})
        foreach(int free in new[]{5,20})
        foreach(int saddle in new[]{70,140})
            Transit(test,retainers,free,saddle);
        RestockAndDeposit(test);
        foreach(int retainers in new[]{4,10})
        foreach(int free in new[]{5,20})
        foreach(bool hub in new[]{true,false})
            MixedTransit(test,retainers,free,hub);
    }
}
