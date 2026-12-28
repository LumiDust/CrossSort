using System.Text.Json;

namespace CrossSort;

internal sealed class PartnerProgress
{
    private string? last;
    private long changed;
    internal string Observe(string progress,long now)
    {
        if(progress!=last){last=progress;changed=now;}
        long minutes=(now-changed)/60000;
        return minutes<3?progress:$"{progress}\n已 {minutes} 分钟未见进度变化，请检查对应插件。可停止跟踪，请勿重复提交。";
    }
}

// The request is always a number of additional crafts, even for recipes with multiple outputs.
internal sealed record ProductionPlan(RecipeBatch Batch,Dictionary<uint,List<Formula>> Recipes,
    Dictionary<uint,Dictionary<uint,int>> Crystals)
{
    internal RecipeBatch[] Finals {get;init;}=[Batch];
    internal static RecipeBatch[] KitOrders(RecipeBatch kit,StockIndex bag,Options rules,
        Dictionary<uint,List<Formula>> recipes,Dictionary<uint,string> skipped)
    {
        List<RecipeBatch> result=[];
        foreach(var (id,n) in kit.Pickup!)
        {
            var mix=kit.Mix?.GetValueOrDefault(id);
            var need=Restock.Count(bag,rules,id,n,mix);
            if(need.Short==0)continue;
            var grade=rules.Rules.GetValueOrDefault(id)?.Quality;
            if(!rules.CanRefill(id) || grade==Quality.HqOnly && mix?.RequiredNQ>0 ||
                grade==Quality.NqOnly && mix?.RequiredHQ>0)
            {skipped[id]="背包规则限制";continue;}
            if(need.Take>0){skipped[id]="仍有可取库存";continue;}
            uint chosen=rules.Targets.GetValueOrDefault(id)?.RecipeId??rules.RecipeChoices.GetValueOrDefault(id);
            var f=recipes.GetValueOrDefault(id)?.FirstOrDefault(x=>x.Product==id && (chosen==0 || x.Id==chosen));
            if(f==null){skipped[id]="无可用配方";continue;}
            int times=f.Crafts(need.Short,0);
            if(times>RecipeBatch.Limit){skipped[id]="超过单次制作上限";continue;}
            result.Add(new(f,times){External=true});
        }
        return result.ToArray();
    }
    internal static string Request(RecipeBatch batch,bool consumeIntermediates)=>ListRequest([batch],consumeIntermediates);
    internal static string ListRequest(RecipeBatch[] batches,bool consumeIntermediates)=>JsonSerializer.Serialize(new
    {
        name="跨仓备料",recipes=batches.Select(batch=>new {recipeId=batch.Recipe.Id,crafts=batch.Times}),
        skipIfEnough=consumeIntermediates,skipFinalIfEnough=false,retainerRestock=false
    });
    internal static string GatherRequest(Dictionary<uint,int> targets)
    {
        if(targets.Count==0 || targets.Any(p=>p.Key==0 || p.Value<=0))throw new InvalidOperationException("采集目标异常。");
        return JsonSerializer.Serialize(new {name="跨仓缺料",exclusive=true,countRetainers=false,
            items=targets.Select(p=>new {itemId=p.Key,quantity=p.Value})});
    }
    internal static JsonElement Reply(string json)
    {
        var result=JsonSerializer.Deserialize<JsonElement>(json);
        if(!result.GetProperty("ok").GetBoolean())
            throw new InvalidOperationException(result.TryGetProperty("error",out var err)?err.GetString():"联动请求被拒绝。");
        return result;
    }
    internal static JsonElement ReadPlan(RecipeBatch batch,string json)=>ReadList([batch],json);
    private static JsonElement ReadList(RecipeBatch[] batches,string json)
    {
        var plan=Reply(json);
        var pending=batches.ToDictionary(b=>b.Recipe.Product);
        foreach(var row in plan.GetProperty("finals").EnumerateArray())
            if(!pending.Remove(row.GetProperty("itemId").GetUInt32(),out var batch) ||
               row.GetProperty("recipeId").GetUInt32()!=batch.Recipe.Id ||
               row.GetProperty("plannedCrafts").GetInt32()!=batch.Times ||
               row.GetProperty("requestedItems").GetInt32()!=checked(batch.Times*batch.Recipe.Yield))
                throw new InvalidOperationException("Vulcan 的配方或制作次数与本次请求不符。");
        if(pending.Count!=0)throw new InvalidOperationException("Vulcan 没有返回全部制作目标。");
        return plan;
    }
    internal static ProductionPlan Parse(RecipeBatch batch,string json,
        Func<uint,Dictionary<uint,int>,Formula?> read)=>ParseList([batch],json,read);
    internal static ProductionPlan ParseList(RecipeBatch[] batches,string json,
        Func<uint,Dictionary<uint,int>,Formula?> read)
    {
        var plan=ReadList(batches,json);
        var result=new ProductionPlan(batches[0],new(),new()){Finals=batches};
        void Add(uint id,uint product)
        {
            var crystals=new Dictionary<uint,int>();
            var f=read(id,crystals);
            if(f==null || f.Product!=product || f.Id!=id || !result.Recipes.TryAdd(product,[f]))
                throw new InvalidOperationException("半成品配方不明确，已取消联动。");
            result.Crystals.Add(product,crystals);
        }
        foreach(var batch in batches)Add(batch.Recipe.Id,batch.Recipe.Product);
        foreach(var p in plan.GetProperty("precrafts").EnumerateArray())
            Add(p.GetProperty("recipeId").GetUInt32(),p.GetProperty("itemId").GetUInt32());
        return result;
    }
    internal SupplyTree Calculate(StockIndex stock,Options settings)
    {
        var goals=Finals.ToDictionary(b=>b.Recipe.Product,b=>new StockTarget(b.Recipe.Id,1));
        var tree=SupplyTree.Calculate(stock,settings,Recipes,goals,Batch,Finals.ToDictionary(b=>b.Recipe.Product,b=>b.Times));
        if(tree.Error!="")throw new InvalidOperationException(tree.Error);
        return tree;
    }
    internal Dictionary<uint,int> CrystalCost(SupplyTree tree)
    {
        Dictionary<uint,int> cost=new();
        foreach(var (id,n) in tree.Crafts)
            foreach(var (item,count) in Crystals[id])cost[item]=checked(cost.GetValueOrDefault(item)+n*count);
        return cost;
    }

    // Compare both engines after withdrawals. Never let a different subrecipe silently start a new gather run.
    internal void CheckExecutionPlan(SupplyTree tree,string json)
    {
        var plan=ReadList(Finals,json);
        var subs=tree.Crafts.Where(p=>!Finals.Any(b=>b.Recipe.Product==p.Key) && p.Value>0)
            .ToDictionary(p=>Recipes[p.Key][0].Id,p=>p.Value);
        var raw=tree.Needs.Where(p=>!Recipes.ContainsKey(p.Key)).ToDictionary();
        foreach(var p in plan.GetProperty("precrafts").EnumerateArray())
            if(!subs.Remove(p.GetProperty("recipeId").GetUInt32(),out int n) || n!=p.GetProperty("crafts").GetInt32())
                throw new InvalidOperationException("Vulcan 试算的半成品数量发生变化。");
        foreach(var p in plan.GetProperty("materials").EnumerateArray())
        {
            var id=p.GetProperty("itemId").GetUInt32();
            if(id<=19)continue; // Crystal costs are verified separately from the crystal inventory.
            if(!raw.Remove(id,out int n) || n!=p.GetProperty("required").GetInt32())
                throw new InvalidOperationException("Vulcan 与当前原料需求不一致。");
        }
        if(raw.Count+subs.Count!=0)throw new InvalidOperationException("Vulcan 试算未覆盖全部用料。");
    }

    internal static (Dictionary<uint,int> Gather,Dictionary<uint,int> Missing) Split(
        SupplyTree tree,StockIndex bag,Options settings,Func<uint,bool> canGather)
    {
        Dictionary<uint,int> gather=new(),missing=new();
        foreach(var (id,count) in tree.Crafts)
            if(count>0 && tree.Required.GetValueOrDefault(id)>0 &&
                settings.Rules.GetValueOrDefault(id)?.Quality is Quality.HqOnly or Quality.NqOnly)
                throw new InvalidOperationException($"半成品 #{id} 限定品质，无法保证自动制作的品质。");
        foreach(var (id,required) in tree.Needs)
        {
            var d=Restock.Count(bag,settings,id,required);
            int held=bag.Find(id).Where(x=>x.Store.Key=="bag").Sum(x=>x.Item.Count);
            if(held!=d.Bag)
                throw new InvalidOperationException($"材料 #{id} 有保护或品质限制，外部插件无法区分。");
            if(d.Short<=0)continue;
            if(settings.GatherMissing && settings.CanRefill(id) && settings.Rules.GetValueOrDefault(id)?.Quality!=Quality.HqOnly && canGather(id))
                gather[id]=checked(held+d.Short);
            else missing[id]=d.Short;
        }
        return (gather,missing);
    }

    internal static CraftExecutor Choose(CraftExecutor mode,bool artisan,bool vulcan)
    {
        if(mode!=CraftExecutor.Vulcan && artisan)return CraftExecutor.Artisan;
        if(mode!=CraftExecutor.Artisan && vulcan)return CraftExecutor.Vulcan;
        throw new InvalidOperationException(mode==CraftExecutor.Vulcan?"指定的 Vulcan 制作接口未就绪。":
            "需要空闲的 Artisan、当前职业且只执行一个配方。多配方请改用自动或 Vulcan。");
    }

    internal static bool MayGather(bool prepareOnly,bool alreadyGathered,int targets,int blocked)=>
        !alreadyGathered && targets>0 && (prepareOnly || blocked==0);

    internal static bool Successful(JsonElement result,string run,bool gathering)
    {
        if(result.GetProperty("runId").GetString()!=run || result.GetProperty("state").GetString()!="completed")return false;
        return gathering?!result.GetProperty("stoppedByCaller").GetBoolean() &&
            result.GetProperty("items").EnumerateArray().All(x=>x.GetProperty("remaining").GetInt32()==0):
            result.GetProperty("allSucceeded").GetBoolean();
    }
}
