using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private DresserCache? dresserCache;
    private long nextDresserRead;
    private bool watchingDresser;
    private string dresserWarning="";
    private bool DresserOwner=>!demo && character!=0 && dresserCache?.Owner==character &&
        client.IsLoggedIn && player.ContentId==character && !condition[ConditionFlag.LoggingOut];
    private DresserSnapshot? DresserData=>DresserOwner?dresserCache?.Snapshot:null;
    private bool DresserLive=>DresserOwner && dresserCache?.Live==true;
    private string DresserStatus=>demo?"示例模式不读取投影台":
        dresserWarning!=""?dresserWarning:
        watchingDresser && !DresserLive?"正在核对投影台…":
        DresserData is {} s?$"投影台{(DresserLive?"实读":"缓存")} · {s.Items.Count} 件 · {s.UsedSlots}/{DresserCache.Capacity} 格 · {s.Seen.ToLocalTime():yyyy-MM-dd HH:mm}"+
            (dresserCache?.Legacy==true?" · 旧缓存，取出前请重新打开投影台":""):
        "暂无投影台缓存 · 手动打开一次即可同步";

    private void ResetDresser(bool example)
    {
        dresserCache=null;nextDresserRead=0;watchingDresser=false;dresserWarning="";
        if(example || character==0)return;
        try
        {
            dresserCache=new(pi.ConfigDirectory.FullName,character);
            dresserCache.Load();
        }
        catch(Exception ex)
        {
            dresserWarning="投影台缓存读取失败，请打开投影台重新同步。";
            log.Warning(ex,"CrossSort 忽略无效投影台缓存");
        }
    }

    private unsafe HashSet<uint>? DresserPlates(MirageManager* manager)
    {
        // The manager holds the saved plates. While editing, there can also
        // be unsaved references which are not reflected in that array.
        if(!manager->GlamourPlatesLoaded || manager->IsApplyingGlamourPlate ||
           Visible("MiragePrismMiragePlate") || Visible("MiragePrismMiragePlateConfirm") ||
           manager->GlamourPlates.Length!=20)return null;
        Span<uint> ids=stackalloc uint[20*12];
        int i=0;
        foreach(ref var plate in manager->GlamourPlates)
        {
            if(plate.ItemIds.Length!=12)return null;
            plate.ItemIds.CopyTo(ids[i..]);i+=12;
        }
        return manager->GlamourPlatesLoaded?DresserCache.PlateIds(ids):null;
    }

    // The native list is filtered and can show multiple entries per slot.
    // Check only its used count against the manager's full 800-slot array.
    private unsafe DresserSlot[]? ReadDresser()
    {
        var agent=AgentMiragePrismPrismBox.Instance();
        var manager=MirageManager.Instance();
        if(agent==null || !agent->IsDataLoaded || agent->Data==null || agent->Data->IsPopulatingList ||
           manager==null || !manager->PrismBoxLoaded)return null;
        int used=agent->Data->UsedSlots;
        var sets=data.GetExcelSheet<MirageStoreSetItem>();
        var items=data.GetExcelSheet<Item>();
        uint[]? Outfit(uint id)
        {
            if(sets.GetRowOrDefault(id) is not {} row)return items.HasRow(id)?null:[];
            return [row.MainHand.RowId,row.OffHand.RowId,row.Head.RowId,row.Body.RowId,row.Hands.RowId,
                row.Legs.RowId,row.Feet.RowId,row.Earrings.RowId,row.Necklace.RowId,row.Bracelets.RowId,row.Ring.RowId];
        }
        var slots=DresserCache.Capture(manager->PrismBoxItemIds,used,Outfit,
            (slot,part)=>manager->IsSetSlotUnlocked(slot,part),manager->PrismBoxStain0Ids,
            manager->PrismBoxStain1Ids,DresserPlates(manager));
        return manager->PrismBoxLoaded && agent->IsDataLoaded && agent->Data!=null && agent->Data->UsedSlots==used &&
            DresserOwner && Ready("MiragePrismPrismBox")!=null?slots:null;
    }

    private unsafe void ObserveDresser()
    {
        // Check pending consent every frame, even when the dresser is closed
        // and inventory reads are throttled.
        if(transferReview is {} review && !review.ObserveSession(player.ContentId,client.TerritoryType,GalleryReady))
        {
            ResetDresserReview();
            dresserNotice="已切换角色或区域，原转存确认已失效。请重新选择装备。";
        }
        if(dresserCache is not {} cache)return;
        long now=Environment.TickCount64;
        if(!watchingDresser && now<nextDresserRead)return;
        try
        {
            if(!DresserOwner || condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51))
            {
                cache.ResetObservation();watchingDresser=false;nextDresserRead=now+300;
                return;
            }
            watchingDresser=Ready("MiragePrismPrismBox")!=null;
            if(!watchingDresser)
            {
                cache.ResetObservation();nextDresserRead=now+300;
                return;
            }
            if(now<nextDresserRead)return;
            bool live=cache.Observe(ReadDresser(),now);
            if(live)dresserWarning="";
            nextDresserRead=now+(live?350:150);
        }
        catch(Exception ex)
        {
            cache.ResetObservation();watchingDresser=false;nextDresserRead=now+5000;
            if(dresserWarning=="")log.Warning(ex,"CrossSort 投影台同步失败");
            dresserWarning="投影台同步失败，稍后自动重试。";
        }
    }
}
