using System.Reflection;
using System.Runtime.Loader;

namespace CrossSort;

public sealed partial class Plugin
{
    private RetainerBridge? retainerBridge;
    private readonly RetainerReadings bridgeReadings=new();
    private BridgeReader? artisanReader,vulcanReader;
    private WeakReference<Assembly>? artisanReaderFailure,vulcanReaderFailure;
    private string bridgeStatus="",artisanReadIssue="",vulcanReadIssue="";
    private long nextBridgeScan;
    private bool bridgeFailed;

    private string BridgeSummary()
    {
        const string disclosure="随插件启停，已安装 Allagan Tools 或接口被占用时自动让出。向本机插件只读提供角色和参与雇员的 ID、可取库存，不会开铃。";
        if(!settings.RetainerIpcBridge)return disclosure+"\n已手动关闭";
        string state=retainerBridge==null?bridgeStatus==""?"等待检测":bridgeStatus:
            retainerBridge.Snapshot==null?"等待参与雇员实读，任务中暂停提供数据":"雇员库存已就绪";
        string Status(string name,BridgeReader? reader,string issue)=>reader!=null?" · "+name:
            issue!=""?"\n"+name+" 仅通用接口 · "+issue:"";
        return disclosure+"\n"+state+Status("Vulcan",vulcanReader,vulcanReadIssue)+Status("Artisan",artisanReader,artisanReadIssue);
    }

    private void DropReader(ref BridgeReader? reader)
    {
        var old=reader;reader=null;
        try{old?.Dispose();}
        catch(Exception e){log.Warning(e,"CrossSort 释放库存读取适配失败");}
    }

    private void CloseBridge()
    {
        var old=retainerBridge;retainerBridge=null;
        if(old!=null)old.Snapshot=null;
        DropReader(ref artisanReader);DropReader(ref vulcanReader);
        artisanReaderFailure=vulcanReaderFailure=null;
        artisanReadIssue=vulcanReadIssue="";
        try{old?.Dispose();}
        catch(Exception e){log.Warning(e,"CrossSort 释放库存接口失败");}
    }
    private void ResetBridge()
    {
        CloseBridge();
        bridgeFailed=false;bridgeStatus="";nextBridgeScan=nextNativeProbe=0;
    }

    private void CheckReader(RetainerBridge bridge,string name,bool installed,ref BridgeReader? reader,
        ref WeakReference<Assembly>? failed,ref string issue)
    {
        var active=installed?AssemblyLoadContext.All.SelectMany(c=>c.Assemblies)
            .Where(a=>!a.IsDynamic && a.GetName().Name==name).Take(2).ToArray():Array.Empty<Assembly>();
        if(active.Length!=1)
        {
            DropReader(ref reader);
            failed=null;
            issue=active.Length==0?"":"重复加载";
            return;
        }
        if(reader?.Assembly==active[0] || (failed!=null && failed.TryGetTarget(out var last) && last==active[0]))return;
        DropReader(ref reader);
        failed=null;
        try
        {
            reader=new(active[0],(id,hq)=>bridge.Snapshot?.Total(id,hq));
            issue="";
        }
        catch(Exception e)
        {
            failed=new(active[0]);
            log.Warning(e,"CrossSort 未接入 "+name+" 的雇员读取入口。");
            issue=e.GetBaseException().Message;
        }
    }

    private void PollBridge(long now,bool probe)
    {
        try
        {
            if(!settings.RetainerIpcBridge || demo || character==0 || !client.IsLoggedIn || player.ContentId!=character)
            {
                if(retainerBridge!=null)ResetBridge();
                return;
            }
            if(bridgeFailed)return;
            if(probe)
            {
                if(RetainerBridge.Conflict(pi,retainerBridge) is {} reason)
                {
                    if(retainerBridge!=null)CloseBridge();
                    bridgeStatus=reason;return;
                }
                if(retainerBridge==null)
                {
                    retainerBridge=new(pi);
                    bridgeStatus="";nextBridgeScan=0;
                    log.Information("CrossSort 雇员库存兼容桥已注册，等待完整实读。");
                }
                CheckReader(retainerBridge,VulcanEntry.PluginName,CommandAvailable("/vulcan"),ref vulcanReader,ref vulcanReaderFailure,ref vulcanReadIssue);
                CheckReader(retainerBridge,ArtisanEntry.PluginName,CommandAvailable("/artisan"),ref artisanReader,ref artisanReaderFailure,ref artisanReadIssue);
            }
            if(retainerBridge is not {} bus)return;
            if(!IpcReady || Running || native!=null || production!=null || requiresRead || !rosterVerified ||
               settings.NoRetainers || BellOpen() || now-Interlocked.Read(ref lastInventoryChange)<600)
            {bus.Snapshot=null;return;}
            if(now<nextBridgeScan)return;
            nextBridgeScan=now+1000;
            bus.Snapshot=BridgeStock.Read(character,InventoryView,bridgeReadings,settings);
        }
        catch(RetainerBridge.ChannelBusy e)
        {
            // A provider appeared between preflight and registration. Recheck on the next probe.
            CloseBridge();bridgeStatus=e.Message+"，兼容桥已暂停";
        }
        catch(Exception e)
        {
            CloseBridge();bridgeFailed=true;
            bridgeStatus="兼容桥未启用 · "+e.GetBaseException().Message+"。可重新检测。";
            log.Warning(e,"CrossSort 库存兼容桥暂停，不影响正常取料。");
        }
    }
}
