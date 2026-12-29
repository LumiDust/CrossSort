using System.Collections;
using System.Reflection;
using HarmonyLib;

namespace CrossSort;

// The recipe browser bypasses StartCraftingList. Tag only the exact plan it
// creates. Commands, IPC, saved lists and other bridge callers remain untouched.
internal sealed class VulcanBrowser : IDisposable
{
    internal sealed record Order(object Snapshot,uint Recipe,int Times,bool Quick);
    private static VulcanBrowser? active;
    private readonly Harmony harmony;
    private readonly MethodInfo factory,bridge,build;
    private readonly PropertyInfo snapshot;
    private readonly Func<object,bool> receive;
    private readonly Action<Exception> failed;
    private readonly MethodInfo tag=typeof(VulcanBrowser).GetMethod(nameof(Remember),BindingFlags.NonPublic|BindingFlags.Static)!;
    private readonly MethodInfo intercept=typeof(VulcanBrowser).GetMethod(nameof(BeforeQueue),BindingFlags.NonPublic|BindingFlags.Static)!;
    private WeakReference<object>? pending;
    private const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Static;

    internal string Issue { get; private set; }="";
    internal VulcanBrowser(Type window,Type list,Harmony harmony,Func<object,bool> receive,Action<Exception> failed)
    {
        this.harmony=harmony;this.receive=receive;this.failed=failed;
        Type Craft(string name)=>window.Assembly.GetType("GatherBuddy.Crafting."+name,true)!;
        var plan=Craft("CraftingExecutionPlan");
        var settings=Craft("RecipeCraftSettings");
        factory=window.GetMethod("CreateBrowserExecutionPlan",Private)??throw new MissingMethodException("CreateBrowserExecutionPlan");
        var args=factory.GetParameters().Select(x=>x.ParameterType).ToArray();
        if(active!=null || factory.ReturnType!=plan || args.Length!=5 || args[0].FullName!="Lumina.Excel.Sheets.Recipe" ||
           !args.Skip(1).SequenceEqual([typeof(int),settings,typeof(bool),typeof(bool)]) ||
           window.GetMethod("StartBrowserCraft",Private,args[..2])?.ReturnType!=typeof(void) ||
           window.GetMethod("StartBrowserQuickSynth",Private,args[..2])?.ReturnType!=typeof(void))
            throw new InvalidOperationException("配方页启动接口已变化。");
        snapshot=plan.GetProperty("PlanningSnapshot",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
            ??throw new MissingMemberException("PlanningSnapshot");
        build=plan.GetMethod("Create",BindingFlags.Static|BindingFlags.Public,[list])??throw new MissingMethodException("Create");
        bridge=Craft("CraftingGatherBridge").GetMethod("StartQueueCraftAndGather",BindingFlags.Static|BindingFlags.Public,
            [plan,Craft("CraftingListConsumableSettings"),typeof(int?)])??throw new MissingMethodException("StartQueueCraftAndGather");
        if(!snapshot.CanRead || snapshot.PropertyType!=list || build.ReturnType!=plan || bridge.ReturnType!=typeof(void) ||
            list.GetProperty("Recipes")?.PropertyType!=typeof(List<>).MakeGenericType(Craft("CraftingListItem")) ||
            list.GetProperty("SkipFinalIfEnough")?.PropertyType!=typeof(bool) ||
            Craft("CraftingListItem").GetProperty("Quantity")?.PropertyType!=typeof(int) ||
            Craft("CraftingListItem").GetProperty("Options")?.PropertyType.GetProperty("NQOnly")?.PropertyType!=typeof(bool))
            throw new InvalidOperationException("配方页执行计划已变化。");
        try
        {
            harmony.Patch(factory,postfix:new HarmonyMethod(tag));
            harmony.Patch(bridge,prefix:new HarmonyMethod(intercept));
            active=this;
        }
        catch
        {
            harmony.Unpatch(factory,tag);
            harmony.Unpatch(bridge,intercept);
            throw;
        }
    }
    private static void Remember(object __result)
    {
        if(active is {Issue:""} instance && __result!=null)instance.pending=new(__result);
    }
    private static bool BeforeQueue(object __0,object? __1,int? __2)
    {
        if(active is not {} self || self.pending==null || !self.pending.TryGetTarget(out var plan) ||
            !ReferenceEquals(__0,plan))return true;
        self.pending=null;
        if(__1!=null || __2!=null)return true;
        Order order;
        try
        {
            var source=self.snapshot.GetValue(plan)??throw new InvalidOperationException("配方页缺少清单。");
            if(VulcanEntry.Value<int>(source,"ID")!=-1 || VulcanEntry.Value<bool>(source,"SkipFinalIfEnough"))return true;
            var copy=VulcanEntry.Copy(source);
            var rows=VulcanEntry.Value<IList>(copy,"Recipes");
            if(rows.Count!=1 || rows[0] is not {} item)throw new InvalidOperationException("配方页数量异常。");
            var recipe=VulcanEntry.Value<uint>(item,"RecipeId");
            var times=VulcanEntry.Value<int>(item,"Quantity");
            var options=item.GetType().GetProperty("Options")!.GetValue(item);
            if(recipe==0 || times<=0)throw new InvalidOperationException("配方或次数无效。");
            order=new(copy,recipe,times,options!=null && VulcanEntry.Value<bool>(options,"NQOnly"));
        }
        catch(Exception e)
        {
            self.Issue=e.GetBaseException().Message;
            self.failed(e.GetBaseException());
            return true;
        }
        // Never replay a start after a job has been accepted.
        return !self.receive(order);
    }
    internal void Continue(Order order)
    {
        if(active!=this)throw new InvalidOperationException("配方页实例已改变。");
        // Rebuild with live inventory, keeping the browser's own macro, quick mode and quality settings.
        var plan=build.Invoke(null,[order.Snapshot])??throw new InvalidOperationException("无法重新核对配方。");
        bridge.Invoke(null,[plan,null,null]);
    }
    public void Dispose()
    {
        if(active!=this)return;
        active=null;pending=null;
        try{harmony.Unpatch(factory,tag);}
        finally{harmony.Unpatch(bridge,intercept);}
    }
}
