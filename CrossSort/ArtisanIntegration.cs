using System.Runtime.Loader;

namespace CrossSort;

public sealed partial class Plugin
{
    private ArtisanEntry? artisanEntry;
    private bool artisanFailed;
    private string artisanIssue="";
    private void DetachArtisan()
    {
        try{artisanEntry?.Dispose();}
        catch(Exception e){log.Warning(e,"CrossSort 无法解除 Artisan 清单联动");}
        artisanEntry=null;
    }
    private void CheckArtisan()
    {
        if(!settings.LinkArtisan || !CommandAvailable("/artisan"))
        {
            DetachArtisan();artisanFailed=false;artisanIssue="";return;
        }
        if(artisanFailed && FailedInstancePresent(artisanFailure))return;
        artisanFailed=false;
        if(artisanEntry!=null)
        {
            var context=AssemblyLoadContext.GetLoadContext(artisanEntry.Assembly);
            if(context!=null && AssemblyLoadContext.All.Contains(context))return;
            DetachArtisan();
        }
        if(PartnerFlag("Artisan.IsBusy")!=false)return;
        var active=AssemblyLoadContext.All.SelectMany(c=>c.Assemblies).Where(a=>!a.IsDynamic &&
            a.GetName().Name==ArtisanEntry.PluginName).ToArray();
        if(active.Length!=1)return;
        artisanFailure=new(active[0]);
        artisanEntry=new(active[0],o=>QueueNative(artisanEntry,o),e=>CaptureIssue(e,"Artisan"));
        artisanIssue="";
        log.Information($"CrossSort 已接入 Artisan 原生清单开始事件 {active[0].GetName().Version}。");
    }
    private NativeStock? ResolveArtisan(NativeList task,StockIndex stock,Func<uint,Formula?> read)
    {
        var list=(ArtisanList)task.Snapshot;
        var entry=(ArtisanEntry)task.Entry;
        task.Gaps=entry.Gaps(list);
        if(task.Gaps.Count==0 || task.Gathered)return null;
        var rows=list.Rows.Select(x=>(Formula:read(x.Id)??throw new InvalidOperationException(
            $"无法读取 Artisan 配方 #{x.Id}。"),x.Count)).ToArray();
        var estimate=ArtisanStock.Resolve(rows,task.Gaps,stock,settings,list.Skip,list.Literal,list.RawOnly,entry.Craftable);
        return new(rows[0].Formula,estimate.Required,estimate.Optional,null,estimate.Formulas);
    }
    private bool GatherForArtisan(NativeList task,StockIndex stock)
    {
        if(!settings.GatherMissing || task.Gaps.Count==0 || !CommandAvailable("/gatherbuddy") || !AutoGatherReady())return false;
        var items=ArtisanStock.GatherTargets(task.Gaps,stock,settings,Gatherable);
        if(items.Count==0)return false;
        // A normal Artisan list remains the sole owner of crafting. Use only
        // GatherBuddy's temporary auto-gather channel, never Vulcan.StartList.
        var remote=new RemoteRun();
        StartRemote(remote,true,ProductionPlan.GatherRequest(items));
        task.Gathering=remote;
        log.Information($"CrossSort Artisan 已交给 GatherBuddy 补采 {items.Count} 种原料。");
        return true;
    }
}
