using System.Text.Json;

namespace CrossSort;

// The request is always a number of additional crafts, even for recipes with multiple outputs.
internal sealed record ProductionPlan(RecipeBatch Batch,Dictionary<uint,List<Formula>> Recipes,
    Dictionary<uint,Dictionary<uint,int>> Crystals)
{
    internal static string Request(RecipeBatch batch,bool consumeIntermediates)=>JsonSerializer.Serialize(new
    {
        name="跨仓备料",recipes=new[]{new {recipeId=batch.Recipe.Id,crafts=batch.Times}},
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
    internal static JsonElement ReadPlan(RecipeBatch batch,string json)
    {
        var plan=Reply(json);
        var final=plan.GetProperty("finals");
        if(final.GetArrayLength()!=1 || final[0].GetProperty("recipeId").GetUInt32()!=batch.Recipe.Id ||
           final[0].GetProperty("itemId").GetUInt32()!=batch.Recipe.Product ||
           final[0].GetProperty("plannedCrafts").GetInt32()!=batch.Times ||
           final[0].GetProperty("requestedItems").GetInt32()!=checked(batch.Times*batch.Recipe.Yield))
            throw new InvalidOperationException("Vulcan 的配方或制作次数与本次请求不符。");
        return plan;
    }
    internal static ProductionPlan Parse(RecipeBatch batch,string json,
        Func<uint,Dictionary<uint,int>,Formula?> read)
    {
        var plan=ReadPlan(batch,json);
        var result=new ProductionPlan(batch,new(),new());
        void Add(uint id,uint product)
        {
            var crystals=new Dictionary<uint,int>();
            var f=read(id,crystals);
            if(f==null || f.Product!=product || f.Id!=id || !result.Recipes.TryAdd(product,[f]))
                throw new InvalidOperationException("半成品配方不明确，已取消联动。");
            result.Crystals.Add(product,crystals);
        }
        Add(batch.Recipe.Id,batch.Recipe.Product);
        foreach(var p in plan.GetProperty("precrafts").EnumerateArray())
            Add(p.GetProperty("recipeId").GetUInt32(),p.GetProperty("itemId").GetUInt32());
        return result;
    }
    internal SupplyTree Calculate(StockIndex stock,Options settings)
    {
        var f=Batch.Recipe;
        var tree=SupplyTree.Calculate(stock,settings,Recipes,new(){{f.Product,new(f.Id,1)}},Batch);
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
        var plan=ReadPlan(Batch,json);
        var subs=tree.Crafts.Where(p=>p.Key!=Batch.Recipe.Product && p.Value>0)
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
            if(settings.Rules.GetValueOrDefault(id)?.Quality!=Quality.HqOnly && canGather(id))
                gather[id]=checked(held+d.Short);
            else missing[id]=d.Short;
        }
        return (gather,missing);
    }

    internal static bool Successful(JsonElement result,string run,bool gathering)
    {
        if(result.GetProperty("runId").GetString()!=run || result.GetProperty("state").GetString()!="completed")return false;
        return gathering?!result.GetProperty("stoppedByCaller").GetBoolean() &&
            result.GetProperty("items").EnumerateArray().All(x=>x.GetProperty("remaining").GetInt32()==0):
            result.GetProperty("allSucceeded").GetBoolean();
    }
}
