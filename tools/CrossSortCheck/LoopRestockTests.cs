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
        var full=bag with { Slots=[new(4552,true,2,999,6),new(4552,false,8,999,6),null,null] };
        test(plan.Missing(full,settings)==0 && plan.Missing(bag,settings)>0,"loop restock isolates overlapping kits");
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
