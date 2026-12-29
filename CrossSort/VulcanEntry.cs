using System.Reflection;
using HarmonyLib;

namespace CrossSort;

// Vulcan v1 IPC can start its own lists, but has no before-start event for native lists.
// Only UI-created plans are held. Never change GBR files, game methods or IPC runs.
internal sealed class VulcanEntry : IDisposable
{
    internal const string PluginName="GatherBuddyReborn";
    internal static readonly Version Supported=new(7,5,8,1501);
    private const string Owner="CrossSort.Vulcan.NativeList";
    private static VulcanEntry? current;
    private readonly MethodInfo start;
    private readonly MethodInfo prefix=typeof(VulcanEntry).GetMethod(nameof(Before),BindingFlags.Static|BindingFlags.NonPublic)!;
    private readonly Harmony harmony=new(Owner);
    private readonly Func<object,bool> receive;
    private readonly Action<Exception> failed;
    private object? passing;
    private readonly VulcanBrowser? browser;
    private readonly string browserInitIssue="";
    internal string BrowserIssue=>browser?.Issue??browserInitIssue;
    internal bool BrowserReady=>browser is {Issue:""};
    internal string Issue {get;private set;}="";
    internal Assembly Assembly=>start.Module.Assembly;
    internal VulcanEntry(Assembly assembly,Func<object,bool> receive,Action<Exception> failed)
    {
        var identity=assembly.GetName();
        if(identity.Name!=PluginName || current!=null)
            throw new InvalidOperationException("Vulcan 插件标识不匹配或已接入。");
        var list=assembly.GetType("GatherBuddy.Crafting.CraftingListDefinition",true)!;
        var window=assembly.GetType("GatherBuddy.Gui.VulcanWindow",true)!;
        start=window.GetMethod("StartCraftingList",BindingFlags.Public|BindingFlags.Static,[list])
            ??throw new MissingMethodException("VulcanWindow.StartCraftingList");
        if(start.ReturnType!=typeof(void) || list.GetMethod("CreateRetainerPlanningSnapshot",Type.EmptyTypes)?.ReturnType!=list ||
            list.GetMethod("CreatePlan",[typeof(bool)])==null || list.GetProperty("ID")?.PropertyType!=typeof(int) ||
            list.GetProperty("RetainerRestock")?.CanWrite!=true || Harmony.GetPatchInfo(start)?.Owners.Contains(Owner)==true)
            throw new InvalidOperationException("Vulcan 清单接口不可用。");
        var plan=list.GetMethod("CreatePlan",[typeof(bool)])!.ReturnType;
        var item=assembly.GetType("GatherBuddy.Crafting.CraftingListItem",true)!;
        var demand=assembly.GetType("GatherBuddy.Crafting.IngredientQualityDemand",true)!;
        if(list.GetProperty("SkipIfEnough")?.PropertyType!=typeof(bool) ||
           list.GetProperty("RetainerRestock")?.PropertyType!=typeof(bool) ||
           plan.GetProperty("Recipes")?.PropertyType!=typeof(List<>).MakeGenericType(item) ||
           item.GetProperty("RecipeId")?.PropertyType!=typeof(uint) || item.GetProperty("IsOriginalRecipe")?.PropertyType!=typeof(bool) ||
           plan.GetProperty("Materials")?.PropertyType!=typeof(Dictionary<uint,int>) ||
           plan.GetProperty("Precrafts")?.PropertyType!=typeof(Dictionary<uint,int>) ||
           plan.GetProperty("IngredientDemands")?.PropertyType!=typeof(Dictionary<,>).MakeGenericType(typeof(uint),demand) ||
           new[]{"RequiredHQ","RequiredNQ","PreferHQ","PreferNQ"}.Any(n=>demand.GetProperty(n)?.PropertyType!=typeof(int)))
            throw new InvalidOperationException("Vulcan 配方、材料或品质字段已变化。");
        this.receive=receive;this.failed=failed;
        harmony.Patch(start,prefix:new HarmonyMethod(prefix));
        current=this;
        try{browser=new(window,list,harmony,receive,failed);}
        catch(Exception e){browserInitIssue=e.GetBaseException().Message;}
    }

    private static bool Before(object __0)
    {
        var entry=current;
        if(entry==null || entry.Issue!="" || __0==null || ReferenceEquals(__0,entry.passing))return true;
        object snapshot;
        try
        {
            if(Value<int>(__0,"ID")<=0)return true; // /vulcan craft uses an ephemeral ID of -1
            snapshot=Copy(__0);
        }
        catch(Exception e)
        {
            entry.Issue=e.GetBaseException().Message;
            entry.failed(e.GetBaseException());
            return true;
        }
        return !entry.receive(snapshot);
    }

    internal static object Copy(object source)
    {
        var copy=source.GetType().GetMethod("CreateRetainerPlanningSnapshot")!.Invoke(source,null)!;
        if(ReferenceEquals(copy,source))throw new InvalidOperationException("无法独立保存本次制作清单。");
        copy.GetType().GetProperty("RetainerRestock")!.SetValue(copy,false);
        return copy;
    }
    internal void Continue(object snapshot)
    {
        if(current!=this || passing!=null)throw new InvalidOperationException("原 Vulcan 实例已失效。");
        if(snapshot is VulcanBrowser.Order order)
        {
            if(browser==null)throw new InvalidOperationException("配方页连接已断开。");
            browser.Continue(order);
            return;
        }
        passing=snapshot;
        try { start.Invoke(null,[snapshot]); }
        finally { passing=null; }
    }
    internal static T Value<T>(object instance,string key)=>
        instance.GetType().GetProperty(key)?.GetValue(instance) is T result
            ?result:throw new InvalidOperationException("Vulcan 缺少清单字段 "+key);
    public void Dispose()
    {
        if(current!=this)return;
        current=null;
        try{browser?.Dispose();}
        finally{harmony.Unpatch(start,prefix);}
    }
}
