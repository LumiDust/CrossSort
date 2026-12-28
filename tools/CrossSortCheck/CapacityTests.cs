using CrossSort;
using Stack=CrossSort.Stack;

internal static class CapacityTests
{
    internal static void Run(Action<bool,string> test)
    {
        static Store StoreOf(string key,params Stack?[] slots)=>new(key,key,slots,default);
        static string Name(uint id)=>id.ToString();
        var item=new Stack(120,false,77,99,6);
        var full=new Stack(121,false,99,99,7,Locked:true);
        List<Store> scope=[StoreOf("bag",item,item,null),StoreOf("A",full),StoreOf("bird",null,null)];
        var rules=new Options{Strict=["bird"]};
        rules.SetNoBag(120,true,"A");
        var failed=Planner.Build(scope,rules,Name);
        var block=failed.Block!;
        test(block is {Unplaced:154,Slots:2} && failed.Result["bag"].SequenceEqual(scope[0].Slots) &&
            block.Rows.SequenceEqual([new("bag",3,CapacityReason.NoBag),new("A",0,CapacityReason.Full),
                new("bird",2,CapacityReason.Strict)]),"Block counts unplaced units and distinguishes strict, full and no bag");
        var open=block.Changes.Single(c=>c.Action==CapacityAction.OpenStore);
        var relaxed=open.Trial(rules);
        var result=Planner.Build(scope,relaxed,Name);
        test(result.Block==null && result.Result["bird"].Sum(x=>x?.Count)==154 && rules.Strict.Contains("bird") &&
            !relaxed.Strict.Contains("bird") && scope[2].Slots.All(x=>x==null),"Block trial never changes live rules or slots");
        var stay=block.Changes.Single(c=>c.Action==CapacityAction.AllowBag).Trial(rules);
        test(!stay.NoBag.Contains(120) && stay.ItemHomes[120]=="A" && rules.NoBagTargets[120]=="A" &&
            Planner.Build(scope,stay,Name).Block==null,"Block single-item exception retains its preferred warehouse");
        var restricted=new Options{AvoidStores=new(){{6,["A"]}},Strict=["bird"]};
        List<Store> remote=[StoreOf("bag",null,null),StoreOf("A",item),StoreOf("bird",null,null)];
        var denied=Planner.Build(remote,restricted,Name).Block!;
        test(denied is {Unplaced:77,Slots:1} && denied.Rows[0].Reason==CapacityReason.OriginalOnly &&
            denied.Rows[1].Reason==CapacityReason.Excluded,"Block 77 stackable items require one slot, empty bag cannot absorb cargo");
        var allow=denied.Changes.Single(c=>c.Action==CapacityAction.AllowGroup).Trial(restricted);
        test(Planner.Build(remote,allow,Name).Block==null && restricted.Avoids(6,"A") && allow.Strict.Contains("bird"),
            "Block restoring one category does not relax other warehouses");
        var prefer=denied.Changes.Single(c=>c.Action==CapacityAction.PreferItem).Trial(restricted);
        test(Planner.Build(remote,prefer,Name).Result["bird"].Contains(item) && prefer.Strict.Contains("bird") &&
            !restricted.ItemHomes.ContainsKey(120),"Block narrow exception only uses the chosen warehouse for this item");
        restricted.TransitOnly=true;
        var transit=Planner.Build(remote,restricted,Name).Block!;
        test(transit.Rows[0]==new CapacityRow("bag",2,CapacityReason.Transit) &&
            !transit.Changes.Any(c=>c.Action==CapacityAction.AllowBag),"Block transit capacity never offered as final storage");
        var partial=new Options{NoBag=[120],Strict=["bird"]};
        List<Store> tight=[StoreOf("bag",item,item),StoreOf("A",null,full),StoreOf("bird",null,null)];
        var leftover=Planner.Build(tight,partial,Name);
        test(leftover.Block is {Unplaced:55,Slots:1} && leftover.Result["A"][0]==null,
            "Block counts only the remainder after trying available slots and rolls back the partial plan");
        tight[1]=StoreOf("A",null,null);
        var recovered=Planner.Build(tight,partial,Name);
        test(recovered.Block==null && recovered.Result["A"].Sum(x=>x?.Count)==154,"Block successful allocation has no stale diagnostic");
        var other=full with{Locked=false};
        var borrowed=new Options{Strict=["bird"],Kits=[new(){Active=true,Items=new(){{121,new(99)}}}]};
        List<Store> swap=[StoreOf("bag",item,null),StoreOf("A",other),StoreOf("bird",null,full)];
        Plan Deposit(Options o)=>Deposits.Build(swap,o,Name,[new(0,default,item)],new Dictionary<Cell,Stack>());
        var refused=Deposit(borrowed);
        test(refused.Block?.Item.Id==121 && refused.Result["bag"][0]==item && refused.Result["A"][0]==other &&
            refused.Deposits==null,"Block borrowed cargo cannot satisfy a kit and keeps the original deposit preview intact");
        var retry=Deposit(refused.Block!.Changes.Single(c=>c.Action==CapacityAction.PreferItem).Trial(borrowed));
        test(retry.Deposits!=null && retry.Block==null && retry.Result["A"][0]==item && retry.Result["bird"].Contains(other) &&
            borrowed.Strict.Contains("bird"),"Block deposit trial preserves the pending deposit without applying a rule");
    }
}
