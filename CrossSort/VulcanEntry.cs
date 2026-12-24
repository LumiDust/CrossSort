using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;

namespace CrossSort;

// Vulcan v1 IPC can start its own lists, but has no before-start event for native lists.
// Only the UI's managed entry point is wrapped. Never change GBR files, game methods or IPC runs.
internal sealed class VulcanEntry : IDisposable
{
    internal const string PluginName="GatherBuddyReborn";
    internal static readonly Version Supported=new(7,5,8,1501);
    private const string Owner="CrossSort.Vulcan.NativeList";
    private static VulcanEntry? current;
    private readonly MethodInfo start;
    private readonly MethodInfo prefix=typeof(VulcanEntry).GetMethod(nameof(Before),BindingFlags.Static|BindingFlags.NonPublic)!;
    private readonly Harmony harmony=new(Owner);
    private readonly Action<object> receive;
    private readonly Action<Exception> failed;
    private object? passing;
    internal Assembly Assembly=>start.Module.Assembly;
    internal VulcanEntry(Assembly assembly,Action<object> receive,Action<Exception> failed)
    {
        var identity=assembly.GetName();
        if(identity.Name!=PluginName || identity.Version!=Supported || current!=null)
            throw new InvalidOperationException("Vulcan 版本不匹配或已接入。");
        var list=assembly.GetType("GatherBuddy.Crafting.CraftingListDefinition",true)!;
        var window=assembly.GetType("GatherBuddy.Gui.VulcanWindow",true)!;
        start=window.GetMethod("StartCraftingList",BindingFlags.Public|BindingFlags.Static,[list])
            ??throw new MissingMethodException("VulcanWindow.StartCraftingList");
        if(start.ReturnType!=typeof(void) || list.GetMethod("CreateRetainerPlanningSnapshot",Type.EmptyTypes)?.ReturnType!=list ||
            list.GetMethod("CreatePlan",[typeof(bool)])==null || list.GetProperty("ID")?.PropertyType!=typeof(int) ||
            list.GetProperty("RetainerRestock")?.CanWrite!=true || Harmony.GetPatchInfo(start)?.Owners.Contains(Owner)==true)
            throw new InvalidOperationException("Vulcan 清单接口不可用。");
        this.receive=receive;this.failed=failed;
        harmony.Patch(start,prefix:new HarmonyMethod(prefix));
        current=this;
    }

    private static bool Before(object __0)
    {
        var entry=current;
        if(entry==null || __0==null || ReferenceEquals(__0,entry.passing))return true;
        try
        {
            if(Value<int>(__0,"ID")<=0)return true; // /vulcan craft uses an ephemeral ID of -1
            var copy=__0.GetType().GetMethod("CreateRetainerPlanningSnapshot")!.Invoke(__0,null)!;
            if(ReferenceEquals(copy,__0))throw new InvalidOperationException("无法独立保存本次制作清单。");
            copy.GetType().GetProperty("RetainerRestock")!.SetValue(copy,false);
            entry.receive(copy);
        }
        catch(Exception e){entry.failed(e.GetBaseException());}
        return false;
    }

    internal void Continue(object snapshot)
    {
        if(current!=this || passing!=null)throw new InvalidOperationException("原 Vulcan 实例已失效。");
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
        harmony.Unpatch(start,prefix);
    }
}
