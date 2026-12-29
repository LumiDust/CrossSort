using System.Collections;
using System.Reflection;
using HarmonyLib;

namespace CrossSort;

// Use the normal UI preflight. Debug previews, IPC starts, "start anyway"
// and ordinary synthesis do not authorize another prep/gather cycle.
internal sealed class ArtisanEntry : IDisposable
{
    internal const string PluginName="Artisan";
    internal static readonly Version Supported=new(5,0,2,0);
    private const string Owner="CrossSort.Artisan.NativeList";
    private const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    private static ArtisanEntry? current;
    private readonly Harmony harmony=new(Owner);
    private readonly MethodInfo start,examine,ingredient;
    private readonly MethodInfo prefix=typeof(ArtisanEntry).GetMethod(nameof(Before),Static)!;
    private readonly Func<object,bool> receive;
    internal string Issue {get;private set;}="";
    private readonly Action<Exception> failed;
    private object? passing;
    internal Assembly Assembly=>start.Module.Assembly;
    internal ArtisanEntry(Assembly assembly,Func<object,bool> receive,Action<Exception> failed)
    {
        if(assembly.GetName().Name!=PluginName || current!=null)
            throw new InvalidOperationException("Artisan 插件标识不匹配或已接入。");
        var list=assembly.GetType("Artisan.CraftingLists.NewCraftingList",true)!;
        start=assembly.GetType("Artisan.UI.ListPreflightWindow",true)!.GetMethod("Start",Static,[list,typeof(bool)])
            ??throw new MissingMethodException("Artisan.ListPreflightWindow.Start");
        examine=assembly.GetType("Artisan.CraftingLists.ListPlan",true)!.GetMethod("Examine",Static,
            [list,typeof(bool),typeof(Dictionary<uint,int>)])??throw new MissingMethodException("Artisan.ListPlan.Examine");
        ingredient=assembly.GetType("CraftingListHelpers",true)!.GetMethod("GetIngredientRecipe",Static,[typeof(uint),typeof(int)])
            ??throw new MissingMethodException("Artisan.GetIngredientRecipe");
        if(start.ReturnType!=typeof(bool))
            throw new InvalidOperationException("Artisan 清单启动接口的返回类型已改变。");
        if(examine.ReturnType.GetProperty("Gaps")==null)
            throw new InvalidOperationException("Artisan 清单预检结果缺少材料缺口字段 Gaps。");
        var row=assembly.GetType("Artisan.CraftingLists.ListItem",true)!;
        var opt=row.GetProperty("ListItemOptions")?.PropertyType;
        var gap=examine.ReturnType.GetProperty("Gaps")!.PropertyType.GetGenericArguments().SingleOrDefault();
        if(list.GetProperty("ID")?.PropertyType!=typeof(int) || list.GetProperty("SkipIfEnough")?.PropertyType!=typeof(bool) ||
           list.GetField("SkipLiteral")?.FieldType!=typeof(bool) || list.GetField("OnlyRestockNonCrafted")?.FieldType!=typeof(bool) ||
           !typeof(IEnumerable<uint>).IsAssignableFrom(list.GetProperty("SuppliedItems")?.PropertyType) ||
           list.GetProperty("Recipes")?.PropertyType!=typeof(List<>).MakeGenericType(row) ||
           row.GetProperty("ID")?.PropertyType!=typeof(uint) || row.GetProperty("Quantity")?.PropertyType!=typeof(int) ||
           opt?.GetProperty("Skipping")?.PropertyType!=typeof(bool) || opt.GetProperty("NQOnly")?.PropertyType!=typeof(bool) ||
           gap?.GetProperty("Short")?.PropertyType!=typeof(int) ||
           gap.GetProperty("Item")?.PropertyType.GetProperty("RowId")?.PropertyType!=typeof(uint))
            throw new InvalidOperationException("Artisan 清单选项或缺料数据结构已变化。");
        if(Harmony.GetPatchInfo(start)?.Owners.Contains(Owner)==true)
            throw new InvalidOperationException("已有 CrossSort 接入 Artisan 清单。请检查是否同时加载了正式版和开发版。");
        this.receive=receive;this.failed=failed;
        harmony.Patch(start,prefix:new HarmonyMethod(prefix));
        current=this;
    }

    private static bool Before(object __0,bool __1,ref bool __result)
    {
        var entry=current;
        if(entry==null || entry.Issue!="" || __1 || __0==null || ReferenceEquals(entry.passing,__0))return true;
        ArtisanList request;
        try
        {
            request=ArtisanList.Capture(__0);
        }
        catch(Exception e)
        {
            entry.Issue=e.GetBaseException().Message;
            entry.failed(e.GetBaseException());
            return true;
        }
        if(request.Rows.Length==0 || !entry.receive(request))return true;
        __result=false;
        return false;
    }

    internal Dictionary<uint,int> Gaps(ArtisanList request)
    {
        request.Validate();
        var result=examine.Invoke(null,[request.Source,false,null])!;
        Dictionary<uint,int> gaps=new();
        foreach(var gap in ArtisanList.Get<IEnumerable>(result,"Gaps"))
        {
            var id=ArtisanList.Get<uint>(ArtisanList.Get<object>(gap,"Item"),"RowId");
            int n=ArtisanList.Get<int>(gap,"Short");
            if(n<=0 || id==0)throw new InvalidOperationException("Artisan 清单缺口无效。");
            if(id>19)gaps.Add(id,n); // crystals remain in Artisan's normal preflight
        }
        return gaps;
    }
    internal bool Craftable(uint id)=>ingredient.Invoke(null,[id,-1])!=null;
    internal bool Continue(ArtisanList request)
    {
        if(current!=this || passing!=null)throw new InvalidOperationException("Artisan 实例已更换。");
        request.Validate();
        passing=request.Source;
        try{return (bool)start.Invoke(null,[passing,false])!;}
        finally{passing=null;}
    }
    public void Dispose()
    {
        if(current!=this)return;
        current=null;
        harmony.Unpatch(start,prefix);
    }
}

internal sealed record ArtisanList(object Source,int Id,bool Skip,bool Literal,bool RawOnly,
    (uint Id,int Count,bool Quick)[] Rows,uint[] Supplied)
{
    internal static T Get<T>(object instance,string name)
    {
        var type=instance.GetType();
        return (type.GetProperty(name)?.GetValue(instance)??type.GetField(name)?.GetValue(instance)) is T result?
            result:throw new InvalidOperationException("Artisan 缺少清单字段 "+name);
    }
    internal static ArtisanList Capture(object source)
    {
        List<(uint,int,bool)> rows=[];
        foreach(var item in Get<IEnumerable>(source,"Recipes"))
        {
            var options=item.GetType().GetProperty("ListItemOptions")!.GetValue(item);
            var count=Get<int>(item,"Quantity");
            if(count<1 || options!=null && Get<bool>(options,"Skipping"))continue;
            rows.Add((Get<uint>(item,"ID"),count,options!=null && Get<bool>(options,"NQOnly")));
        }
        return new(source,Get<int>(source,"ID"),Get<bool>(source,"SkipIfEnough"),Get<bool>(source,"SkipLiteral"),
            Get<bool>(source,"OnlyRestockNonCrafted"),rows.ToArray(),Get<IEnumerable<uint>>(source,"SuppliedItems").Order().ToArray());
    }
    internal void Validate()
    {
        var actual=Capture(Source);
        if(Id!=actual.Id || Skip!=actual.Skip || Literal!=actual.Literal || RawOnly!=actual.RawOnly ||
            !Rows.SequenceEqual(actual.Rows) || !Supplied.SequenceEqual(actual.Supplied))
            throw new InvalidOperationException("Artisan 清单已修改，请从清单重新开始。");
    }
}
