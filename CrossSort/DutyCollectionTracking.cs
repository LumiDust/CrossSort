using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly DutyObservations dutyObservation=new();
    private readonly Dictionary<uint,DutySet> dutySets=[];
    private sealed record DutyRole(uint Id,string Name,uint[] Items);
    private sealed record DutyDetails(DutyGear[] Gear,DutyRole[] Roles);
    private readonly Dictionary<uint,DutyDetails> dutyDetails=[];

    // 在国服实际数据中核对整个列表。缺少任一行时不缩小分母。
    private DutySet? GetDutySet(uint id)
    {
        if(dutySets.TryGetValue(id,out var cached))return cached;
        if(!DutyGearCatalog.Items.TryGetValue(id,out var items) || items.Length==0 ||
           data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(id) is not {} content ||
           content.Name.IsEmpty)return null;
        var sheet=data.GetExcelSheet<Item>();
        foreach(uint item in items)
            if(sheet.GetRowOrDefault(item) is not {} row || row.EquipSlotCategory.RowId==0 || row.Name.IsEmpty)return null;
        return dutySets[id]=new(id,content.Name.ToString(),content.ContentType.RowId,content.ClassJobLevelRequired,items);
    }

    // 使用物品表自身的可装备职业分组，保留剑盾、首饰等独立部件。仅缓存静态资料。
    private DutyDetails DetailsFor(DutySet duty)
    {
        if(dutyDetails.TryGetValue(duty.Id,out var details))return details;
        var sheet=data.GetExcelSheet<Item>();
        var gear=duty.Items.Select(sheet.GetRow).Select(DutyGear.From).ToArray();
        var groups=gear.GroupBy(i=>i.Group).Select(g=>new DutyRole(g.Key,
            string.IsNullOrWhiteSpace(g.First().GroupName)?"其他":g.First().GroupName,
            g.OrderBy(i=>i.Slot).ThenBy(i=>i.Id).Select(i=>i.Id).ToArray())).ToArray();
        return dutyDetails[duty.Id]=new(gear,groups);
    }

    private string QueryDutyCollectionV2(string request)
    {
        if(!framework.IsInFrameworkUpdateThread)return DutyCollectionIpc.Unknown;
        var owner=character;
        if(!IpcReady || !DutyCollectionIpc.TryParse(request,owner,out var id))return DutyCollectionIpc.Unknown;
        try
        {
            if(TryDutyCollection(id,out _,out _) && IpcReady && owner==character && GetDutySet(id) is {} duty)
                return DutyCollectionIpc.Details(owner,duty,DetailsFor(duty).Gear,collectionBook);
        }
        catch(Exception ex){log.Warning(ex,"无法核实副本装备收藏明细");}
        return DutyCollectionIpc.Unknown;
    }

    // 物品变更事件和仓库日志可能晚于退本。两次读取角色实物并核对，供调用方区分未就绪和未收齐。
    private bool TryDutyCollection(uint conditionId,out int collected,out int total)
    {
        collected=total=0;
        try
        {
            if(!framework.IsInFrameworkUpdateThread || !GalleryReady || Running ||
               collectionBook is not {} book || book.Owner!=character)
            {
                dutyObservation.Reset();
                return false;
            }
            if(GetDutySet(conditionId) is not {} duty)return false;
            var probe=dutyObservation.For(conditionId);
            long stamp=Interlocked.Read(ref lastInventoryChange);
            uint zone=client.TerritoryType;
            long now=Environment.TickCount64;
            bool? cached=probe.Cached(character,zone,conditionId,stamp,now,book);
            if(cached==false)return false;
            if(!cached.HasValue)
            {
                if(objects.LocalPlayer==null || !ReadDutyGear(duty.Items,out var found) ||
                   !GalleryReady || character!=book.Owner || zone!=client.TerritoryType ||
                   stamp!=Interlocked.Read(ref lastInventoryChange))
                {
                    probe.Unavailable();
                    return false;
                }
                int count=book.Count;
                if(!probe.Accept(character,zone,conditionId,stamp,now,found,book))return false;
                RecordKnownGear();
                if(book.Count!=count)galleryMatches=null;
            }
            var progress=DutyProgress.Count(duty.Items,book.Has);
            if(progress.Total==0)return false;
            collected=progress.Collected;
            total=progress.Total;
            return true;
        }
        catch(Exception ex)
        {
            dutyObservation.Reset();
            log.Warning(ex,"CrossSort 暂时无法核实副本套装");
            return false;
        }
    }

    private static unsafe bool ReadDutyGear(uint[] items,out uint[] found)
    {
        found=[];
        var manager=InventoryManager.Instance();
        if(manager==null)return false;
        foreach(ref var operation in manager->PendingOperations)
            if(!operation.IsEmpty)return false;
        List<uint> gear=[];
        foreach(var source in EquipmentPages)
        {
            var page=manager->GetInventoryContainer(source);
            if(page==null || !page->IsLoaded || page->Type!=source || page->Size is 0 or >100 || page->Items==null ||
               (uint)source<4 && page->Size!=35 ||
               source==InventoryType.EquippedItems && (page->Size<14 || page->Items[0].ItemId==0))
                return false;
            for(int i=0;i<page->Size;i++)
            {
                var slot=&page->Items[i];
                if(slot->ItemId==0)continue;
                if(slot->IsSymbolic || slot->Slot!=i || slot->Container!=page->Type)return false;
                uint id=slot->GetBaseItemId();
                if(id==0)return false;
                if(Array.BinarySearch(items,id)<0)continue;
                if(slot->Quantity!=1)return false;
                gear.Add(id);
            }
        }
        found=gear.ToArray();
        return true;
    }
}
