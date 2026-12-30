using CrossSort;
using Newtonsoft.Json;

internal static class ExchangeKitTests
{
    internal static void Run(Action<bool,string> test)
    {
        static bool Allowed(uint id)=>id!=999;
        var daily=new SupplyKit{Name="收藏兑换备料",Active=true,Items=new(){{201,new(2)}}};
        var o=new Options{Kits=[daily]};
        Dictionary<uint,int> targets=new(){{201,10},{202,4},{203,3},{204,1}};
        ExchangeKitReview Preview()=>new(o,71,targets,Allowed);
        SupplyKit? Apply(ExchangeKitReview draft)=>draft.Apply(o,71,targets,Allowed);
        var start=Preview();
        test(o.Kits.Count==1 && o.ExchangeKitId==Guid.Empty && start.Selected.SetEquals(targets.Keys) &&
            start.Apply(o,72,targets,Allowed)==null && start.Apply(new(),71,targets,Allowed)==null,
            "Exchange review is read-only and bound to the character and settings");
        targets[201]++;
        test(Apply(start)==null && o.Kits.Count==1,"Exchange invalidates a changed target with the same token IDs");
        targets[201]--;
        start.Selected.Remove(204);
        var kit=Apply(start)!;
        test(!o.Enabled(kit) && kit.Name!=daily.Name && o.Kits.Count==2 && o.ExchangeKitId==kit.Id &&
            kit.Items.Count==3 && kit.Items[201]==new KitAmount(10) && daily.Items[201]==new KitAmount(2) &&
            !o.ExchangeKitBaseline.ContainsKey(204) && Apply(start)==null,
            "Exchange creates one inactive kit, writes selected absolute totals and ignores duplicate clicks");
        targets.Remove(204);
        kit.Name="本周兑换";
        kit.Active=true;
        o=JsonConvert.DeserializeObject<Options>(JsonConvert.SerializeObject(o))!;
        o.NormalizeKits();
        kit=o.LinkedExchangeKit()!;
        var unchanged=Preview();
        test(unchanged.Selected.Count==0 && Apply(unchanged)==null && kit.Name=="本周兑换" && o.Kits.Count==2 &&
            o.KitGoals()[201].Total==10 && o.KitGoals(excludeExchange:true)[201].Total==2,
            "Exchange follows the saved ID after rename and never accumulates its own enabled target");
        kit.Items[201]=new(12);
        kit.Items[202]=new(4,0,4);
        kit.Items.Remove(203);
        kit.Items[204]=new(7);
        targets=new(){{201,9},{202,5},{203,6},{204,8},{205,2},{206,4}};
        var edited=Preview();
        test(edited.Selected.SetEquals([205u,206u]) && edited.Rows.Count(r=>r.Change==ExchangeKitChange.Edited)==3 &&
            edited.Rows.Single(r=>r.Id==203).Change==ExchangeKitChange.Deleted &&
            o.KitGoals(excludeExchange:true)[201].Total==12,
            "Exchange preserves manual quantities, quality changes, deleted rows and hand-added entries");
        edited.Selected.Add(201);
        test(Apply(edited)==null && !kit.Items.ContainsKey(205),"Exchange refuses a forged selection atomically");
        edited.Selected.Remove(201);
        test(Apply(edited)==kit && kit.Active && kit.Items[201].Total==12 && kit.Items[202].Nq==4 &&
            !kit.Items.ContainsKey(203) && kit.Items[204].Total==7 && Preview().Selected.Count==0,
            "Exchange preserves enabled state and manual deletions across subsequent imports");
        targets=new(){{205,5}};
        var delta=Preview();
        test(delta.Selected.SetEquals([205u]) && delta.Rows.Single(r=>r.Id==206).Change==ExchangeKitChange.Remove &&
            Apply(delta)==kit && kit.Items[205].Total==5 && kit.Items[206].Total==4,
            "Exchange updates only selected rows and never silently removes old goals");
        targets.Clear();
        var empty=Preview();
        test(empty.Selected.Count==0 && Apply(empty)==null && kit.Items.ContainsKey(205),
            "Exchange empty goals leave the existing kit untouched by default");
        empty.Selected.Add(205);
        test(Apply(empty)==kit && !kit.Items.ContainsKey(205) && !o.ExchangeKitBaseline.ContainsKey(205) &&
            kit.Items[206].Total==4 && kit.Items[201].Total==12,
            "Exchange explicitly removing an obsolete target clears just that row and baseline");
        targets=new(){{206,9},{207,2}};
        var stale=Preview();
        kit.Items[206]=new(8);
        test(Apply(stale)==null && kit.Items[206].Total==8 && !kit.Items.ContainsKey(207),
            "Exchange rejects manual edits made after opening the review");
        stale=Preview();
        o.SetNoBag(207,true);
        test(Apply(stale)==null && !kit.Items.ContainsKey(207),"Exchange rechecks refill restrictions before writing");
        o.Rules[208]=new(1,Refill:false);o.Rules[209]=new(1,Quality.HqOnly);
        o.ProtectedGear.Add(210);
        targets=new(){{207,2},{208,4},{209,4},{210,2},{999,1},{1,5},{211,0},{212,1000000},{1000001,2}};
        var blocked=Preview();
        test(blocked.Selected.Count==0 && blocked.Rows.Count(r=>r.Change==ExchangeKitChange.Blocked)==targets.Count &&
            Apply(blocked)==null,"Exchange rejects disabled, protected, invalid and incompatible token requests");
        targets=new(){{220,1}};
        stale=Preview();
        o.Kits.Remove(kit);
        var next=Preview();
        test(Apply(stale)==null && next.Recreate && Apply(next) is {Active:false} replacement &&
            replacement.Id!=kit.Id && replacement.Items.Keys.SequenceEqual([220u]) && o.ExchangeKitBaseline.Count==1 &&
            o.Kits[0].Items[201].Total==2,"Exchange deleted lists require a new confirmation and never attach by name");
    }
}
