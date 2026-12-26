using Dalamud.Game.ClientState.Conditions;
using Lumina.Excel.Sheets;
using State=FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;

namespace CrossSort;

public sealed partial class Plugin
{
    private CabinetCache? cabinetCache;
    private (uint Id,uint Row)[] cabinetCatalog=[];
    private uint[] cabinetIds=[];
    private long nextCabinetRead,cabinetClosingUntil,cabinetRetry;
    private bool watchingCabinet,cabinetReady;
    private byte[] lastCabinetState=[];
    private string cabinetWarning="";

    private void LoadCabinetCache()
    {
        cabinetCache=null;watchingCabinet=cabinetReady=false;lastCabinetState=[];
        nextCabinetRead=cabinetClosingUntil=cabinetRetry=0;cabinetWarning="";
        if(demo || character==0)return;
        cabinetCache=new(pi.ConfigDirectory.FullName,character);
        try{cabinetCache.Load();}
        catch(Exception ex)
        {
            cabinetWarning="缓存无效，请打开收藏柜重新同步。";
            log.Warning(ex,"CrossSort 忽略无效收藏柜缓存");
        }
    }

    private void CabinetSyncFailed(Exception ex)
    {
        cabinetCache?.InvalidateRead();
        cabinetRetry=Environment.TickCount64+5000;
        if(cabinetWarning=="")log.Warning(ex,"CrossSort 收藏柜同步失败");
        cabinetWarning="收藏柜同步失败，请重新开柜核对。";
    }

    // Also run while CrossSort is closed or executing its own storage queue.
    private unsafe void ObserveCabinet(bool changed)
    {
        long now=Environment.TickCount64;
        if(cabinetCache==null)return;
        if(demo || !client.IsLoggedIn || character==0 || character!=player.ContentId || condition[ConditionFlag.LoggingOut])
            cabinetCache.InvalidateRead();
        if(now<cabinetRetry)return;
        if(demo || !client.IsLoggedIn || character==0 || character!=player.ContentId ||
           condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))
        {
            watchingCabinet=cabinetReady=false;cabinetClosingUntil=0;
            cabinetCache.ResetObservation();
            return;
        }
        if(!changed && now<nextCabinetRead)return;
        try
        {
            // Observe the two native lists only. Never open, dismiss or answer
            // the preceding SelectString menu from the manual inventory watcher.
            bool deposit=CabinetOpen();
            bool open=deposit || Ready("CabinetWithdraw")!=null;
            if(open!=watchingCabinet)
            {
                watchingCabinet=open;cabinetReady=false;
                if(open)
                {
                    cabinetCache.InvalidateRead();
                    lastCabinetState=[];
                    cabinetCache.ResetObservation();
                    log.Debug("CrossSort 收藏柜原生窗口已就绪 · "+(deposit?"放入道具":"取出道具"));
                }
                else cabinetClosingUntil=now+800;
            }
            nextCabinetRead=now+100;
            if(!open && (now>=cabinetClosingUntil || Visible("SelectString")))return;
            var ui=State.Instance();
            if(ui==null || !ui->Cabinet.IsCabinetLoaded() || ui->Cabinet.UnlockedItems.Count==0)
            {
                if(open)cabinetCache.InvalidateRead();
                cabinetCache.ResetObservation();cabinetReady=false;
                return;
            }
            // The bytes are a change token only. The SDK resolves membership.
            // Do not call IsItemInCabinet thousands of times for an idle list.
            var state=ui->Cabinet.UnlockedItems.AsSpan();
            if(!changed && state.SequenceEqual(lastCabinetState))return;
            lastCabinetState=[];
            if(cabinetCatalog.Length==0)
            {
                cabinetCatalog=data.GetExcelSheet<Cabinet>().Where(r=>r.Item.RowId!=0)
                    .Select(r=>(Id:r.Item.RowId,Row:r.RowId)).OrderBy(x=>x.Id).ToArray();
                cabinetIds=cabinetCatalog.Select(x=>x.Id).ToArray();
            }
            List<uint> stored=[];
            foreach(var (id,row) in cabinetCatalog)
                if(ui->Cabinet.IsItemInCabinet(row))stored.Add(id);
            if(!ui->Cabinet.IsCabinetLoaded() || character!=player.ContentId)return;
            if(cabinetCache.Observe(cabinetIds,stored.ToArray(),now,open))
            {
                if(open && !cabinetReady)
                    log.Information($"CrossSort 收藏柜已同步 · {(deposit?"放入道具":"取出道具")} · 已收录 {stored.Count} 件");
                lastCabinetState=state.ToArray();
                cabinetWarning="";cabinetReady=open;
            }
        }
        catch(Exception ex){CabinetSyncFailed(ex);}
    }

    private void RememberStored(uint id)
    {
        if(demo || character==0 || character!=player.ContentId || cabinetCache==null)return;
        try{cabinetCache.ConfirmStored(id);}
        catch(Exception ex){CabinetSyncFailed(ex);}
    }

    private bool FreshCabinetRead=>!demo && character!=0 && character==player.ContentId &&
        client.IsLoggedIn && cabinetWarning=="" && !watchingCabinet && cabinetCache?.ReadThisLogin==true;
    private bool CachedBox(GearOrder order)=>FreshCabinetRead && cabinetCache!.CanOpen(order);

    // Display and planning can use either source. Deposits always call InCabinet.
    private bool? KnownCabinet(GearUse use)
    {
        if(use.Cabinet==null || demo || character==0 || character!=player.ContentId || !client.IsLoggedIn)return null;
        if(watchingCabinet && (CabinetOpen() || Visible("CabinetWithdraw")) && InCabinet(use.Cabinet) is bool live)return live;
        return cabinetCache?.Contains(use.Id);
    }

    private bool CabinetEligible(GearAdvice a)=>CabinetCache.Eligible(a,KnownCabinet);
    private string CabinetSummary()=>cabinetWarning!=""?cabinetWarning:
        watchingCabinet && !cabinetReady?"正在同步收藏柜…":
        cabinetCache?.ReadAt is {} at?$"收藏柜{(cabinetReady?"实读":"缓存")} · 已收录 {cabinetCache.Count} 件 · {at.LocalDateTime:yyyy-MM-dd HH:mm}":
        "暂无收藏柜缓存 · 手动打开一次即可同步";
}
