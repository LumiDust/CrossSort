using System.Reflection;
using HarmonyLib;

namespace CrossSort;

// These two clients check the installed plugin name before querying the call gates.
// Limit adaptation to the retainer count path. Never enable a vendor, DataShare,
// native retainer controller, or a global "AllaganTools installed" flag.
internal sealed class BridgeReader : IDisposable
{
    private const BindingFlags Any=BindingFlags.Public|BindingFlags.NonPublic;
    private const BindingFlags Static=Any|BindingFlags.Static;
    private const string Owner="CrossSort.Compatibility.RetainerCounts";
    private static volatile BridgeReader? artisan,vulcan;
    private readonly Harmony harmony=new(Owner);
    private readonly MethodInfo original,prefix;
    private readonly FieldInfo? plugin,config,disabled;
    private readonly Func<uint,bool,int?> count;
    internal Assembly Assembly=>original.Module.Assembly;

    internal BridgeReader(Assembly assembly,Func<uint,bool,int?> count)
    {
        this.count=count;
        bool isArtisan=assembly.GetName().Name==ArtisanEntry.PluginName;
        if(isArtisan)
        {
            var type=assembly.GetType("Artisan.IPC.RetainerInfo",true)!;
            original=type.GetMethod("GetRetainerItemCount",Static,[typeof(uint),typeof(bool),typeof(bool)])
                ??throw new MissingMethodException("GetRetainerItemCount");
            var entry=assembly.GetType("Artisan.Artisan",true)!;
            plugin=entry.GetField("P",Static);
            config=entry.GetField("Config",Any|BindingFlags.Instance);
            disabled=config?.FieldType.GetField("DisableAllaganTools",Any|BindingFlags.Instance);
            if(artisan!=null || original.ReturnType!=typeof(int) || original.GetParameters()[2].Name!="hqOnly" ||
               plugin?.FieldType!=entry || disabled?.FieldType!=typeof(bool))
                throw new InvalidOperationException("Artisan 雇员库存查询已变化");
            prefix=typeof(BridgeReader).GetMethod(nameof(ReadArtisan),Static)!;
        }
        else
        {
            if(assembly.GetName().Name!=VulcanEntry.PluginName || vulcan!=null)
                throw new InvalidOperationException("无法识别雇员库存调用方");
            var type=assembly.GetType("GatherBuddy.Crafting.RetainerItemQuery",true)!;
            original=type.GetMethod("get_IsReady",Static,Type.EmptyTypes)??throw new MissingMethodException("get_IsReady");
            var api=assembly.GetType("GatherBuddy.Plugin.AllaganTools",true)!;
            if(original.ReturnType!=typeof(bool) ||
               api.GetField("ItemCount",Static)?.FieldType!=typeof(Func<uint,ulong,uint,uint>) ||
               api.GetField("ItemCountHQ",Static)?.FieldType!=typeof(Func<uint,ulong,uint,uint>) ||
               api.GetField("ItemCountOwned",Static)?.FieldType!=typeof(Func<uint,bool,uint[],uint>) ||
               api.GetField("GetCharactersOwnedByActive",Static)?.FieldType!=typeof(Func<bool,HashSet<ulong>>))
                throw new InvalidOperationException("Vulcan 雇员库存查询已变化");
            prefix=typeof(BridgeReader).GetMethod(nameof(ReadVulcan),Static)!;
        }
        if(Harmony.GetPatchInfo(original)?.Owners.Contains(Owner)==true)
            throw new InvalidOperationException("已有雇员库存兼容桥");
        harmony.Patch(original,prefix:new HarmonyMethod(prefix));
        if(isArtisan)artisan=this;else vulcan=this;
    }

    private static bool ReadArtisan(uint __0,bool __2,ref int __result)
    {
        var a=artisan;
        if(a==null || __0<=19)return true;
        try
        {
            if(a.plugin!.GetValue(null) is not {} instance || a.config!.GetValue(instance) is not {} cfg ||
               a.disabled!.GetValue(cfg) is not false || a.count(__0,__2) is not int quantity)return true;
            __result=quantity;return false;
        }
        catch{return true;}
    }

    private static bool ReadVulcan(ref bool __result)
    {
        if(vulcan?.count(0,false)==null)return true;
        __result=true;return false;
    }

    public void Dispose()
    {
        if(artisan==this)artisan=null;
        else if(vulcan==this)vulcan=null;
        else return;
        harmony.Unpatch(original,prefix);
    }
}
