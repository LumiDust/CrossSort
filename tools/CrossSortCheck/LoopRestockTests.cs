namespace CrossSort;

internal static class LoopRestockTests
{
    public static void Run(Action<bool,string> test)
    {
        var kit=new SupplyKit {Items={[4552]=new(10,2,8)}};
        var settings=new Options();
        var any=new SupplyKit {Items={[4552]=new(10)}};
        var held=new Store("bag","bag",[new(4552,true,2,999,6),null,null],DateTime.Now);
        var one=new Store("123","A",[new(4552,true,8,999,6),new(4552,false,4,999,6),null],DateTime.Now);
        var two=new Store("456","B",[new(4552,false,4,999,6),null,null],DateTime.Now);
        var merged=new LoopRestockPlan(any,settings,1).Build([held,one,two],settings,i=>i.ToString());
        test(merged.MinimumFree>=1 && merged.Visits.Count==1 && merged.Visits.SelectMany(v=>v.Moves).All(m=>m.Item.Hq),
            "any grade fills the existing HQ stack without visiting two retainers");
        var empty=held with {Slots=[null,null,null,null]};
        var few=new LoopRestockPlan(new(){Items={[4552]=new(8)}},settings).Build([empty,one,two],settings,i=>i.ToString());
        test(few.Visits.Count==1,"unrestricted restock prefers a single store over fragmented NQ");
        settings.Rules[4552]=new(Quality:Quality.NqFirst);
        var alternate=new LoopRestockPlan(any,settings,1).Build([held,one,two],settings,i=>i.ToString());
        test(alternate.Goal["bag"][0] is {Hq:true,Count:10} && alternate.MinimumFree>=1,
            "preferred NQ may fall back to HQ when splitting would use the reserve");
        settings.Rules.Remove(4552);
        var graded=new SupplyKit {Items={[4552]=new(10,2,4)}};
        var mixed=new LoopRestockPlan(graded,settings).Build([held,one,two],settings,i=>i.ToString());
        test(mixed.Goal["bag"].OfType<Stack>().Where(x=>!x.Hq).Sum(x=>x.Count)>=4,
            "a flexible remainder never erases a minimum grade");
        // One retainer has everything in 36 small stacks. Two others can
        // supply it in 18 stacks, even after the single-item trial cap.
        var ids=Enumerable.Range(4600,9).Select(i=>(uint)i).ToArray();
        var longKit=new SupplyKit{Items=ids.ToDictionary(id=>id,_=>new KitAmount(8))};
        var small=ids.SelectMany(id=>Enumerable.Repeat(new Stack(id,true,2,999,6),4)).ToArray();
        var large=ids.Select(id=>new Stack(id,false,4,999,6)).ToArray();
        var longer=new LoopRestockPlan(longKit,settings,1).Build([
            empty with{Slots=new Stack?[19]},one with{Slots=small},
            two with{Slots=large},new("789","C",large.ToArray(),DateTime.Now)],settings,i=>i.ToString());
        test(longer.MinimumFree>=1 && longer.Goal["bag"].OfType<Stack>().Count()==ids.Length &&
            longer.Goal["bag"].OfType<Stack>().All(x=>!x.Hq && x.Count==8),
            "flexible restock still tries the original feasible mix after the alternate grade budget is exhausted");
        settings.Kits.Add(new SupplyKit { Active=true,Items={[4552]=new(50),[4553]=new(10)} });
        var plan=new LoopRestockPlan(kit,settings);
        var bag=new Store("bag","bag",[new(4552,false,5,999,6),null,null,null,null],DateTime.Now);
        var source=new Store("123","retainer",[new(4552,true,2,999,6),new(4552,false,40,999,6),
            new(4553,false,50,999,6),null,null],DateTime.Now);
        var path=plan.Build([bag,source],settings,id=>id.ToString());
        test(path.Count>0 && path.Visits.SelectMany(v=>v.Moves).All(m=>m.Item.Id==4552),
            "loop restock restricts moves to selected list");
        test(new LoopRestockPlan(kit,settings,path.MinimumFree).Build([bag,source],settings,id=>id.ToString()).Count==path.Count,
            "loop restock accepts the exact spare slot threshold");
        bool reserveBlocked=false;
        try{new LoopRestockPlan(kit,settings,path.MinimumFree+1).Build([bag,source],settings,id=>id.ToString());}
        catch(InvalidOperationException e){reserveBlocked=e.Message.Contains("空格") || e.Message.Contains("未开始取货");}
        test(reserveBlocked,"loop restock blocks the entire trip before using a reserved slot");
        var full=bag with { Slots=[new(4552,true,2,999,6),new(4552,false,8,999,6),null,null] };
        test(plan.Missing(full,settings)==0 && plan.Missing(bag,settings)>0,"loop restock isolates overlapping kits");
        var task=LoopRequest.ParseInventory($"{Guid.NewGuid():N}|123|5|0|4552:10:8:2",123)!;
        var temporary=task.RestockKit!;
        var inline=new LoopRestockPlan(temporary,settings);
        test(inline.Missing(full,settings)==0 && inline.Missing(bag,settings)>0 &&
            inline.Build([bag,source],settings,id=>id.ToString()).Visits.SelectMany(v=>v.Moves)
                .SequenceEqual(path.Visits.SelectMany(v=>v.Moves)) &&
            settings.Kits.Count==1 && settings.Kits[0].Items[4552].Total==50,
            "Inventory temporary list yields the exact existing transfer plan and keeps saved kit untouched");
        settings.NoBag.Add(4552);
        test(!inline.Matches(temporary,settings),"Inventory temporary list stops on a new no-bag rule");
        settings.NoBag.Remove(4552);
        bool Denied(Store store)
        {
            try{ plan.Build([bag,store],settings,id=>id.ToString()); return false; }
            catch(InvalidOperationException){return true;}
        }
        test(Denied(source with { Cached=true }) && Denied(source with { Key="bird" }),
            "loop restock rejects cache and saddlebag");
        test(Denied(source with { Slots=[new(4552,false,50,999,6),null] }),
            "loop restock rejects insufficient HQ without partial run");
        kit.Items[4552]=new(11,2,9);
        test(!plan.Matches(kit,settings),"loop restock rejects changed kit");
    }
}
