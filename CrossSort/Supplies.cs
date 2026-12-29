using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed record StockTarget(uint RecipeId,int Amount);
public sealed partial class Options
{
    public bool ShowRecipeNote {get;set;}=true;
    public bool ExpandRecipes {get;set;}=true;
    public Dictionary<uint,uint> RecipeChoices {get;set;}=new();
    public bool KeepSpace {get;set;}=true;
    public HashSet<uint> Handy {get;set;}=[];
    public Dictionary<uint,StockTarget> Targets {get;set;}=new();
}

internal sealed record Formula(uint Id,uint Product,int Yield,Dictionary<uint,int> Materials)
{
    internal static Formula? Read(Recipe row,Dictionary<uint,int>? crystals=null)
    {
        uint product=row.ItemResult.RowId;
        if(product is 0 or >int.MaxValue || row.AmountResult==0)return null;
        Dictionary<uint,int> materials=new();
        var ids=row.Ingredient;
        var amounts=row.AmountIngredient;
        for(int i=0;i<Math.Min(ids.Count,amounts.Count);i++)
        {
            uint id=ids[i].RowId;
            if(id is 0 or >int.MaxValue || amounts[i]==0)continue;
            var dest=id<=19?crystals:materials;
            if(dest!=null)dest[id]=dest.GetValueOrDefault(id)+amounts[i];
        }
        return materials.Count==0?null:new(row.RowId,product,row.AmountResult,materials);
    }
    internal static Dictionary<uint,List<Formula>> Index(IEnumerable<Recipe> sheet)
    {
        Dictionary<uint,List<Formula>> result=new();
        foreach(var row in sheet)
        {
            if(Read(row) is not {} formula)continue;
            if(!result.TryGetValue(formula.Product,out var choices))result[formula.Product]=choices=[];
            choices.Add(formula);
        }
        return result;
    }
    public int Crafts(int target,int current)=> checked((Math.Max(0,target-current)+Yield-1)/Yield);
}

// A notebook click requests additional crafts. Never subtract finished goods,
// expand subrecipes, or import the character's saved stock targets here.
internal sealed record RecipeBatch(Formula Recipe,int Times)
{
    // A linked job freezes its verified withdrawal targets for transfer recovery.
    internal IReadOnlyDictionary<uint,int>? Pickup {get;init;}
    internal bool External {get;init;}
    internal QuickQuote? Withdrawal {get;init;}
    internal bool FromKit {get;init;}
    internal bool FromAdvice {get;init;}
    internal KitApproval? Approval {get;init;}
    internal IReadOnlyDictionary<uint,MaterialMix>? Mix {get;init;}
    public const int Limit=999;
    internal int ShortKinds(StockIndex stock,Options options)=>DirectNeeds().Needs.Count(p=>
        Restock.Count(stock,options,p.Key,p.Value,Mix?.GetValueOrDefault(p.Key)).Short>0);
    internal SupplyTree DirectNeeds()
    {
        if(Times is <1 or >Limit)throw new ArgumentOutOfRangeException(nameof(Times));
        var tree=new SupplyTree{Mix=Mix,Withdrawal=Withdrawal,Approval=Approval};
        if(Pickup!=null)
        {
            foreach(var (id,n) in Pickup)tree.Needs[id]=n;
            return tree;
        }
        foreach(var (id,amount) in Recipe.Materials)
            tree.Needs[id]=checked(amount*Times);
        return tree;
    }
}

internal record Location(Store Store,int Slot,Stack Item,bool Included);
internal sealed class StockIndex
{
    internal readonly Dictionary<uint,List<Location>> ById=new();
    internal StockIndex(IEnumerable<Store> stores,Func<string,bool> included)
    {
        foreach(var store in stores)
        {
            bool active=included(store.Key);
            for(int i=0;i<store.Slots.Length;i++)
            {
                if(store.Slots[i] is not {} x)continue;
                if(!ById.TryGetValue(x.Id,out var rows))ById[x.Id]=rows=[];
                rows.Add(new(store,i,x,active));
            }
        }
    }
    internal IEnumerable<Location> Find(uint id)=>ById.TryGetValue(id,out var rows)?rows:[];
    internal static bool Allowed(Stack x,Quality q)=>x.Hq?q!=Quality.NqOnly:q!=Quality.HqOnly;
    internal int Stock(uint id,Rule? rule=null,bool bagOnly=false)=>Find(id)
        .Where(x=>x.Included && !x.Item.Locked && (!bagOnly || x.Store.Key=="bag") &&
                    Allowed(x.Item,rule?.Quality??Quality.Any)).Sum(x=>x.Item.Count);
}

// A node is visited only after every parent has contributed its demand.
// In particular two foods sharing flour use the same stock and batch yield.
internal sealed class SupplyTree
{
    internal QuickQuote? Withdrawal {get;init;}
    internal IReadOnlyDictionary<uint,MaterialMix>? Mix {get;init;}
    internal KitApproval? Approval {get;init;}
    internal readonly Dictionary<uint,Formula> Formulas=new();
    internal readonly Dictionary<uint,int> Required=new(),Crafts=new(),Needs=new();
    internal string Error="";
    internal static SupplyTree Calculate(StockIndex stock,Options options,
        Dictionary<uint,List<Formula>> recipes,Dictionary<uint,StockTarget>? targets=null,RecipeBatch? additional=null,
        IReadOnlyDictionary<uint,int>? forcedCrafts=null)
    {
        targets??=options.Targets;
        var tree=new SupplyTree();
        var visiting=new HashSet<uint>();
        var seen=new HashSet<uint>();
        var order=new List<uint>();
        void Visit(uint id)
        {
            if(tree.Error!="" || seen.Contains(id))return;
            if(!visiting.Add(id) || visiting.Count>32)
            {tree.Error=$"配方 #{id} 循环或层数过多，请更换配方或关闭半成品展开。";return;}
            var target=targets.GetValueOrDefault(id);
            var variants=recipes.GetValueOrDefault(id);
            var row=target?.RecipeId??(additional!=null?0:options.RecipeChoices.GetValueOrDefault(id));
            var formula=row==0?variants?.FirstOrDefault():variants?.FirstOrDefault(f=>f.Id==row);
            if(target!=null && (target.Amount is <=0 or >9999 || formula==null))
            {tree.Error=$"成品 #{id} 的备料设置无效，请重新选择配方和目标。";return;}
            if(formula!=null && (additional!=null || options.ExpandRecipes || target!=null))
            {
                tree.Formulas[id]=formula;
                foreach(uint next in formula.Materials.Keys)Visit(next);
            }
            order.Add(id);seen.Add(id);visiting.Remove(id);
        }
        foreach(uint root in targets.Keys)Visit(root);
        if(tree.Error!="")return tree;
        try
        {
            for(int i=order.Count-1;i>=0;i--)
            {
                uint id=order[i];
                int need=tree.Required.GetValueOrDefault(id);
                if(!tree.Formulas.TryGetValue(id,out var formula))
                {
                    if(need>0)tree.Needs[id]=need;
                    continue;
                }
                var rule=options.Rules.GetValueOrDefault(id);
                int available=stock.Stock(id,rule);
                bool bagOnly=!options.CanRefill(id) || forcedCrafts!=null && !options.PickupPrecrafts;
                int take=Math.Min(need,bagOnly?stock.Stock(id,rule,true):available);
                if(take>0)tree.Needs[id]=take;
                int goal=targets.GetValueOrDefault(id)?.Amount??0;
                int missing=checked(need-take+Math.Max(0,goal-(available-take)));
                int crafts=tree.Crafts[id]=forcedCrafts?.TryGetValue(id,out int forced)==true?forced:
                    additional?.Recipe.Product==id?additional.Times:formula.Crafts(missing,0);
                foreach(var (part,count) in formula.Materials)
                    tree.Required[part]=checked(tree.Required.GetValueOrDefault(part)+count*crafts);
            }
        }
        catch(OverflowException){tree.Error="备料数量过大，请调低成品目标。";}
        return tree;
    }
}
