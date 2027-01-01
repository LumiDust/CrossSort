using System.Collections;
using System.Reflection;
using System.Runtime.Loader;

namespace CrossSort;

public sealed partial class Plugin
{
    // DR owns both price and submission. Only keep a string across plugin
    // reloads, never a module instance or a cached "enabled" decision.
    private const string OriginalRetainerModule="AutoRetainerWork";
    private string? drRetainerModule;
    private long nextDrDiscovery;

    private bool? DrPricing()
    {
        try
        {
            var ipc=pi.GetIpcSubscriber<string,bool?>("DailyRoutines.IsModuleEnabled");
            if(!ipc.HasFunction){drRetainerModule=null;return null;}
            if(ipc.InvokeFunc(drRetainerModule??OriginalRetainerModule) is bool enabled)return enabled;
            // Unknown name. New DR builds publish a different internal name.
            // Discover it on demand, but still require a live IPC answer.
            drRetainerModule=null;
            long now=Environment.TickCount64;
            if(now<nextDrDiscovery)return null;
            nextDrDiscovery=now+3000;
            if(!pi.InstalledPlugins.Any(p=>p.IsLoaded && p.InternalName=="DailyRoutines"))return null;
            var type=AssemblyLoadContext.All.SelectMany(c=>c.Assemblies)
                .Where(a=>!a.IsDynamic && a.GetName().Name=="DailyRoutines")
                .Select(a=>a.GetType("DailyRoutines.Manager.ModuleManager")).OfType<Type>().SingleOrDefault();
            const BindingFlags flags=BindingFlags.Public|BindingFlags.Static|BindingFlags.FlattenHierarchy;
            var manager=type?.GetMethod("InstanceNullable",flags)?.Invoke(null,null);
            if(manager==null || type!.GetProperty("Modules")?.GetValue(manager) is not IEnumerable modules ||
               RetainerModuleName(modules) is not {} id || ipc.InvokeFunc(id) is not bool active)return null;
            drRetainerModule=id;
            return active;
        }
        catch(Exception){return null;}
    }

    private static string? RetainerModuleName(IEnumerable modules)
    {
        string? match=null;
        foreach(var module in modules)
        {
            if(module==null)continue;
            var type=module.GetType();
            if(type.GetProperty("Info")?.GetValue(module) is not {} info)continue;
            var title=info.GetType().GetProperty("Title")?.GetValue(info) as string;
            if(title is not ("自动管理雇员" or "Auto Retainer Routines" or "リテイナーの自動管理"))continue;
            if(match!=null)return null;
            match=type.GetProperty("ModuleName")?.GetValue(module) as string;
            if(string.IsNullOrWhiteSpace(match))return null;
        }
        return match;
    }

    private static string PricingBlock(bool? enabled)=>enabled switch
    {
        true=>"",
        false=>"请先在 Daily Routines 启用「自动管理雇员」并设置「自动雇员改价」。",
        null=>"无法核实 DR「自动管理雇员」状态，请检查 Daily Routines 是否已加载。"
    };

    // Latch loss of the reviewed module until a fresh review. A receipt
    // already in flight can still be read, but must not start a new offer.
    private bool ListingPricingReady(Listing sale)
    {
        if(sale.Dr==true)sale.Dr=DrPricing();
        return sale.Dr==true;
    }
}
