using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private void BeginKitPickup(RecipeBatch batch)
    {
        BeginNotebook(batch,true);
        if(!Running && production is {Phase:Stage.Pickup})
            EndProduction(noteMessage==""?"未能开始取件，已停止联动。":noteMessage);
    }

    private void PlanKitProduction(Production task,long now)
    {
        var kit=task.Kit!;
        if(!Ordered("bag") || Read(Bag,140) is not {} slots)
        {task.Status="等待背包格位稳定";return;}
        Remember("bag","背包",slots);
        var bag=new StockIndex([stores["bag"]],_=>true);
        if(task.Finished || kit.ShortKinds(bag,settings)==0)
        {
            EndProduction(KitResult(kit,stores["bag"]));
            return;
        }
        bool linked=ApiReady();
        if(linked && !GbrIdle() || Partners(true).Block!=""){task.Status="等待采集与制作插件空闲";return;}
        var orders=ProductionPlan.KitOrders(kit,bag,settings,Recipes,task.Skipped);
        if(orders.Length==0){EndProduction(KitResult(kit,stores["bag"]));return;}
        ProductionPlan plan;
        if(linked)
            plan=ProductionPlan.ParseList(orders,GbrCall("Vulcan.GetPlan",ProductionPlan.ListRequest(orders,false)),
                (id,crystals)=>data.GetExcelSheet<Recipe>().GetRowOrDefault(id) is {} row?Formula.Read(row,crystals):null);
        else
        {
            if(orders.Length!=1 || orders[0].Recipe.Id>ushort.MaxValue ||
               !pi.GetIpcSubscriber<ushort,int,object>("Artisan.CraftItem").HasAction || PartnerFlag("Artisan.IsBusy")!=false)
            {EndProduction("已取可用成品。多配方需要 Vulcan，单配方也可用 Artisan。");return;}
            var f=orders[0].Recipe;
            var row=data.GetExcelSheet<Recipe>().GetRow(f.Id);
            Dictionary<uint,int> crystals=[];
            if(player.ClassJob.RowId!=row.CraftType.RowId+8 || Formula.Read(row,crystals)?.Product!=f.Product)
            {EndProduction("已取可用成品。单独使用 Artisan 需要切换到对应制作职业。");return;}
            task.DirectArtisan=true;
            plan=new(orders[0],new(){{f.Product,[f]}},new(){{f.Product,crystals}});
        }
        var tree=plan.Calculate(new(LookupStores(),Included),settings);
        CheckKitIngredients(kit,tree);
        task.Plan=plan;
        task.Phase=Stage.Pickup;
        task.Status=$"制作 {orders.Length} 种，正在核对仓库原料";
        log.Information($"CrossSort 物资清单取件后生成 {orders.Length} 个制作目标，共 {orders.Sum(b=>b.Times)} 次。");
        if(tree.Required.Keys.All(id=>bag.Stock(id,settings.Rules.GetValueOrDefault(id))>=tree.Required[id]))
        {task.Verify(now);return;}
        BeginKitPickup(plan.Batch with{Pickup=tree.Needs});
    }

    private void CheckKitIngredients(RecipeBatch kit,SupplyTree tree)
    {
        foreach(var (id,amount) in tree.Required)
            if(amount>0 && kit.Pickup!.ContainsKey(id))
                throw new InvalidOperationException($"「{Name(id)}」同时是清单目标与配方用料，为避免消耗留存物品，已停止制作。");
    }

    private void CompleteCraft(Production task,long now,string result)
    {
        if(task.Kit==null){EndProduction(result);return;}
        task.Finished=true;
        task.Verify(now);
        task.Status="正在核对实际产量和品质";
    }
}
