using System.Collections;

namespace CrossSort;

public enum CraftExecutor { Auto, Artisan, Vulcan }

public sealed partial class Options
{
    public bool LinkVulcan {get;set;}=true;
    public bool LinkArtisan {get;set;}=true;
    public bool PickupPrecrafts {get;set;}=true;
    public bool GatherMissing {get;set;}=true;
    public CraftExecutor CraftEngine {get;set;}
    public bool ReviewProcurement {get;set;}
}

// Both native planners provide totals for the next withdrawal pass.
internal sealed record NativeStock(Formula? First,Dictionary<uint,int> Raw,Dictionary<uint,int> Parts,
    Dictionary<uint,MaterialMix>? Mix,Dictionary<uint,Formula> Formulas)
{
    internal static NativeStock ResolveVulcan(object snapshot,Func<uint,Formula?> read)
    {
        static T Get<T>(object item,string name)=>item.GetType().GetProperty(name)?.GetValue(item) is T value
            ?value:throw new InvalidOperationException("无法识别 Vulcan 字段 "+name);
        var plan=snapshot.GetType().GetMethod("CreatePlan",[typeof(bool)])!.Invoke(snapshot,[false])!;
        Dictionary<uint,Formula> formulas=new();
        Formula? first=null;
        foreach(var item in Get<IEnumerable>(plan,"Recipes"))
        {
            var row=Get<uint>(item,"RecipeId");
            var f=read(row)??throw new InvalidOperationException($"无法读取 Vulcan 配方 #{row}。");
            first??=f;
            if(!Get<bool>(item,"IsOriginalRecipe"))formulas[f.Product]=f;
        }
        Dictionary<uint,MaterialMix> mix=new();
        foreach(DictionaryEntry p in Get<IDictionary>(plan,"IngredientDemands"))
        {
            var value=p.Value!;
            mix[(uint)p.Key]=new(Get<int>(value,"RequiredHQ"),Get<int>(value,"RequiredNQ"),
                Get<int>(value,"PreferHQ"),Get<int>(value,"PreferNQ"));
        }
        var raw=Get<Dictionary<uint,int>>(plan,"Materials");
        var parts=Get<bool>(snapshot,"SkipIfEnough")?Get<Dictionary<uint,int>>(plan,"Precrafts"):new();
        foreach(var (id,n) in raw.Concat(parts))
        {
            if(id<=19)continue;
            if(n<=0 || !mix.TryGetValue(id,out var q) || q.RequiredHQ<0 || q.RequiredNQ<0 ||
                q.PreferNQ<0 || q.PreferHQ<0 || checked(q.RequiredHQ+q.RequiredNQ+q.PreferNQ+q.PreferHQ)!=n)
                throw new InvalidOperationException($"Vulcan 材料 #{id} 数量或品质有冲突。");
        }
        return new(first,raw,parts,mix,formulas);
    }

    internal bool NeedsInventory(StockIndex bag,Options settings)=>(settings.PickupPrecrafts?Parts.Concat(Raw):Raw)
        .Any(p=>p.Key>19 && settings.CanRefill(p.Key) &&
            Restock.Count(bag,settings,p.Key,p.Value,Mix?[p.Key]).Short>0);

    // The native planner already expanded intermediate recipes. Do not add
    // optional precrafts a second time on top of their raw materials.
    internal SupplyTree Materials()
    {
        var tree=new SupplyTree{Mix=Mix};
        foreach(var (id,n) in Raw)if(id>19 && n>0)tree.Needs[id]=n;
        return tree;
    }

    internal Dictionary<uint,int> MissingRaw(StockIndex bag,Options settings)
    {
        Dictionary<uint,int> result=new();
        foreach(var (id,n) in Raw)
        {
            if(id<=19)continue;
            var need=Restock.Count(bag,settings,id,n,Mix?.GetValueOrDefault(id));
            if(need.Short+need.Take>0)result[id]=need.Short+need.Take;
        }
        return result;
    }

    internal RecipeBatch? Next(StockIndex stock,Options settings)
    {
        if(First==null)return null;
        Dictionary<uint,int> Available(Dictionary<uint,int> input)=>input.Where(p=>p.Key>19 &&
            Restock.Count(stock,settings,p.Key,p.Value,Mix?[p.Key]).Take>0).ToDictionary();
        var needs=settings.PickupPrecrafts?Available(Parts):new();
        if(needs.Count>0)
        {
            // If we can take a finished intermediate, wait for the caller to recalculate
            // before taking any of its inputs, including nested intermediates.
            var visited=new HashSet<uint>();
            void DeferChildren(uint id)
            {
                if(!visited.Add(id) || !Formulas.TryGetValue(id,out var f))return;
                foreach(uint part in f.Materials.Keys)
                {
                    needs.Remove(part);DeferChildren(part);
                }
            }
            foreach(uint id in needs.Keys.ToArray())DeferChildren(id);
            if(needs.Count==0)throw new InvalidOperationException("半成品依赖出现循环。");
        }
        else needs=Available(Raw);
        return needs.Count==0?null:new RecipeBatch(First,1){Pickup=needs,Mix=Mix};
    }
}
