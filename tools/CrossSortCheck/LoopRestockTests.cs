namespace CrossSort;

internal static class LoopRestockTests
{
    public static void Run(Action<bool,string> test)
    {
        var kit=new SupplyKit {Items={[4552]=new(10,2,8)}};
        var settings=new Options();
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
