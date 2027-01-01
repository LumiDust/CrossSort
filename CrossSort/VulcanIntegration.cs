using System.Reflection;
using System.Runtime.Loader;
using Dalamud.Plugin;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed class NativeList(IDisposable entry,object snapshot,ulong owner,uint zone,bool opened,int section)
    {
        internal readonly IDisposable Entry=entry;
        internal bool Artisan=>Entry is ArtisanEntry;
        internal string Partner=>Artisan?"Artisan":Snapshot is VulcanBrowser.Order b?
            $"Vulcan 配方页 {(b.Quick?"简易":"普通")} #{b.Recipe} ×{b.Times}":"Vulcan";
        internal RemoteRun? Gathering;
        internal bool Gathered;
        internal Dictionary<uint,int> Gaps=new();
        internal readonly object Snapshot=snapshot;
        internal readonly ulong Owner=owner;
        internal uint Zone=zone;
        internal readonly bool WasOpen=opened;
        internal readonly int Section=section;
        internal long Next,Deadline=Environment.TickCount64+20000;
        internal bool Reading,Picking,CheckedScope;
        internal (SupplyTree Tree,StockIndex Stock)? Shopping;
        internal bool Reviewed;
        internal int Passes;
        internal void Recheck()
        {
            Reading=Picking=false;
            Next=Environment.TickCount64+850;
            Deadline=Next+20000;
        }
    }
    private VulcanEntry? vulcanEntry;
    private NativeList? native;
    private long nextNativeProbe;
    private bool vulcanFailed,gatherApiReady;
    private string vulcanIssue="";
    private WeakReference<Assembly>? vulcanFailure,artisanFailure;
    private static bool FailedInstancePresent(WeakReference<Assembly>? reference)=>
        reference!=null && reference.TryGetTarget(out var instance) &&
        AssemblyLoadContext.GetLoadContext(instance) is {} context && AssemblyLoadContext.All.Contains(context);
    private static Assembly? ResolveHarmony(AssemblyLoadContext _,AssemblyName name)
    {
        if(name.Name!="0Harmony")return null;
        var host=typeof(IDalamudPlugin).Assembly;
        var context=AssemblyLoadContext.GetLoadContext(host)!;
        return context.Assemblies.FirstOrDefault(a=>a.GetName().Name==name.Name) ??
            context.LoadFromAssemblyPath(Path.Combine(Path.GetDirectoryName(host.Location)!,"0Harmony.dll"));
    }
    private void RegisterNative()
    {
        AssemblyLoadContext.GetLoadContext(typeof(Plugin).Assembly)!.Resolving+=ResolveHarmony;
        framework.Update+=PollNative;
    }
    private void UnregisterNative()
    {
        framework.Update-=PollNative;
        CloseBridge();
        native=null;
        DetachVulcan();DetachArtisan();
        AssemblyLoadContext.GetLoadContext(typeof(Plugin).Assembly)!.Resolving-=ResolveHarmony;
    }
    private void DetachVulcan()
    {
        try{vulcanEntry?.Dispose();}
        catch(Exception e){log.Warning(e,"CrossSort 无法解除 Vulcan 清单联动");}
        vulcanEntry=null;
    }
    private void CheckVulcan()
    {
        if(!settings.LinkVulcan || !CommandAvailable("/vulcan"))
        {
            DetachVulcan();vulcanFailed=false;vulcanIssue="";return;
        }
        if(vulcanFailed && FailedInstancePresent(vulcanFailure))return;
        vulcanFailed=false;
        if(vulcanEntry!=null)
        {
            var context=AssemblyLoadContext.GetLoadContext(vulcanEntry.Assembly);
            if(context!=null && AssemblyLoadContext.All.Contains(context))return;
            DetachVulcan();
        }
        var active=AssemblyLoadContext.All.SelectMany(c=>c.Assemblies).Where(a=>!a.IsDynamic &&
            a.GetName().Name==VulcanEntry.PluginName).ToArray();
        if(active.Length!=1 || !GbrIdle())return;
        vulcanFailure=new(active[0]);
        vulcanEntry=new(active[0],o=>QueueNative(vulcanEntry,o),e=>CaptureIssue(e,"Vulcan"));
        vulcanIssue=vulcanEntry.BrowserIssue;
        log.Information($"CrossSort 已接入 Vulcan 原生清单开始事件 {active[0].GetName().Version}，配方页={vulcanEntry.BrowserReady}。");
        if(!vulcanEntry.BrowserReady)log.Warning("CrossSort 配方页保留原生行为。"+vulcanIssue);
    }
    private void CaptureIssue(Exception exception,string partner)
    {
        log.Warning(exception,"CrossSort "+partner+" 接口变化，已保留原生启动。");
        if(native==null)productionResult=partner+" 已使用原生流程。"+exception.Message;
    }
    private bool QueueNative(IDisposable? entry,object snapshot)
    {
        if(entry==null || demo || !client.IsLoggedIn || character==0 || character!=player.ContentId ||
           (entry is ArtisanEntry?!settings.LinkArtisan:!settings.LinkVulcan))return false;
        if(NewTaskBlocked)
        {
            productionResult="已有任务，未重复启动清单。";return true;
        }
        productionResult="";
        if(retainerBridge!=null)retainerBridge.Snapshot=null;
        native=new(entry,snapshot,character,client.TerritoryType,opened,section);
        log.Information($"CrossSort {native.Partner} 原生清单开始核对库存。");
        return true;
    }
    private void FailNative(Exception exception,string partner)
    {
        log.Warning(exception,"CrossSort "+partner+" 清单联动中断");
        if(native==null)productionResult=partner+" 联动未确认。"+exception.GetBaseException().Message;
        else StopNative(exception.GetBaseException().Message);
    }
    private void StopNative(string reason)
    {
        if(native is not {} t)return;
        native=null;opened=t.WasOpen;section=t.Section;returnToNote=false;
        if(t.Gathering!=null)reason+=" "+CancelRemote(t.Gathering);
        if(Running)EndTour(reason);
        productionResult=t.Partner+" 未开始制作。"+reason;
        log.Information("CrossSort "+productionResult);
    }
    private void PollNative(IFramework _)
    {
        long now=Environment.TickCount64;
        PollBridge(now,now>=nextNativeProbe);
        if(now>=nextNativeProbe)
        {
            nextNativeProbe=now+2000;
            try{gatherApiReady=CommandAvailable("/gatherbuddy") && AutoGatherReady();}
            catch{gatherApiReady=false;} // The partner can reload between IPC probes.
            try { CheckVulcan(); }
            catch(Exception e)
            {
                vulcanFailed=true;vulcanIssue=e.GetBaseException().Message;DetachVulcan();
                log.Warning(e,"CrossSort 未接入 Vulcan。保留原生清单行为。");
            }
            try { CheckArtisan(); }
            catch(Exception e)
            {
                artisanFailed=true;DetachArtisan();
                artisanIssue=e is InvalidOperationException ? e.Message : "未能接入清单，请在 Dalamud 日志中查看 CrossSort 记录。";
                log.Warning(e,"CrossSort 未接入 Artisan。保留原生清单行为。");
            }
        }
        if(native is not {} t || now<t.Next)return;
        t.Next=now+250;
        try
        {
            bool connected=t.Artisan?t.Entry==artisanEntry && CommandAvailable("/artisan"):
                t.Entry==vulcanEntry && CommandAvailable("/vulcan");
            if(connected && t.Gathering==null && Running && bellTransit!=null && character==t.Owner &&
               !demo && error=="" && LoadingTransfer(player.ContentId,now))return;
            if(!connected || !client.IsLoggedIn || player.ContentId!=t.Owner || t.Owner!=character ||
               demo || error!="" || condition[ConditionFlag.LoggingOut])
            {StopNative("角色或插件已改变。");return;}
            if(t.Gathering is {} gather)
            {
                t.Next=now+750;
                if(condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51))return;
                ((ArtisanList)t.Snapshot).Validate();
                if(!RemoteComplete(gather,now))return;
                t.Gathering=null;t.Gathered=true;t.Zone=client.TerritoryType;
                t.Recheck();t.Deadline=now+45000;return;
            }
            if(bellTransit!=null && Running)return;
            if(client.TerritoryType!=t.Zone){StopNative("场景已改变。");return;}
            var partners=Partners(true);
            bool busy=partners.Block!="" || (!t.Artisan || partners.Gather) && !GbrIdle();
            if(Running)
            {
                if(t.Snapshot is ArtisanList activeList)activeList.Validate();
                if(busy)StopNative("其他制作或采集任务已启用。");
                return;
            }
            if(t.Picking || t.Reading){StopNative("库存操作被取消。");return;}
            if(partners.Block!=""){StopNative(partners.Block);return;}
            if(now>t.Deadline){StopNative("等待仓库关闭或角色空闲超时。");return;}
            if(busy || sortDialog || production!=null || order!=null || UnsafeWindow())
            {StopNative("已有其他任务或操作尚未结束。");return;}
            if(t.Shopping!=null)return;
            if(BellOpen() || PickupBlock()!="" || Environment.TickCount64<linkHoldUntil)return;
            var slots=Read(Bag,140);
            if(slots==null || !Ordered("bag"))return;
            Remember("bag","背包",slots);
            var stock=new StockIndex(LookupStores(),Included);
            Formula? ReadRow(uint id)=>data.GetExcelSheet<Recipe>().GetRowOrDefault(id) is {} r?Formula.Read(r):null;
            var plan=t.Artisan?ResolveArtisan(t,stock,ReadRow):NativeStock.ResolveVulcan(t.Snapshot is VulcanBrowser.Order b?b.Snapshot:t.Snapshot,ReadRow);
            if(plan==null){if(BlockingReason()=="")HandBack(t);return;}
            if(plan.First==null){StopNative("当前清单没有需要制作的配方。");return;}
            if(!t.Gathered && !t.CheckedScope && (MissingScope || requiresRead) &&
                plan.NeedsInventory(new([stores["bag"]],Included),settings))
            {
                t.Reading=true;Open();section=6;
                StartTour();return;
            }
            var batch=t.Gathered?null:plan.Next(stock,settings);
            if(batch!=null)
            {
                if(++t.Passes>32){StopNative("已达补货轮次上限，请检查库存。");return;}
                t.Picking=true;
                log.Information($"CrossSort {t.Partner} 第 {t.Passes} 轮取料，共 {batch.Pickup!.Count} 种。");
                BeginNotebook(batch,true);
                if(!Running && t.Picking && native==t)StopNative(noteMessage);
                return;
            }
            // Mounted admission applies only to a warehouse visit, never to crafting.
            if(BlockingReason()!="")return;
            if(settings.ReviewProcurement && !t.Reviewed && !t.Gathered)
            {
                var raw=plan.Materials();
                if(MaterialEstimate.Read(raw,stock,settings,Price).Rows.Any(r=>r.Short>0))
                {
                    t.Shopping=(raw,stock);
                    t.Deadline=now+120000;
                    return;
                }
            }
            if(!t.Artisan)
            {
                var missing=plan.MissingRaw(new([stores["bag"]],_=>true),settings);
                if(missing.Count!=0 && !settings.GatherMissing){StopNative("已关闭自动补采，仍缺 "+Describe(missing));return;}
                if(t.Snapshot is VulcanBrowser.Order && t.Passes==0)
                {
                    string note=missing.Count==0?"背包材料已齐，无需取料。":
                        $"所选仓库没有可取的材料，仍缺 {missing.Count} 种，交回 Vulcan。";
                    log.Information($"CrossSort {t.Partner} {note}");
                    toasts.ShowNormal(note);
                }
            }
            if(t.Artisan && !t.Gathered && GatherForArtisan(t,stock))return;
            HandBack(t);
        }
        catch(Exception e){FailNative(e,t.Partner);}
    }

    private void HandBack(NativeList t)
    {
        native=null;opened=t.WasOpen;section=t.Section;returnToNote=false;nextRead=0;
        if(t.Entry is ArtisanEntry artisan)artisan.Continue((ArtisanList)t.Snapshot);
        else ((VulcanEntry)t.Entry).Continue(t.Snapshot);
        log.Information($"CrossSort {t.Partner} 已交还原生清单，取料 {t.Passes} 轮。");
    }
}
