using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly DutyObservation dutyObservation=new();
    private readonly Dictionary<uint,DutySet> dutySets=[];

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

    // 物品变更事件和仓库日志可能晚于退本。两次读取角色实物并核对，供调用方区分未就绪和未收齐。
    private bool TryDutyCollection(uint conditionId,out int collected,out int total)
    {
        collected=total=0;
        try
        {
            if(!framework.IsInFrameworkUpdateThread || !GalleryReady || Running ||
               collectionBook is not {} book || book.Owner!=character ||
               GetDutySet(conditionId) is not {} duty)
            {
                dutyObservation.Reset();
                return false;
            }
            long stamp=Interlocked.Read(ref lastInventoryChange);
            uint zone=client.TerritoryType;
            long now=Environment.TickCount64;
            bool? cached=dutyObservation.Cached(character,zone,conditionId,stamp,now,book);
            if(cached==false)return false;
            if(!cached.HasValue)
            {
                if(objects.LocalPlayer==null || !ReadDutyGear(duty.Items,out var found) ||
                   !GalleryReady || character!=book.Owner || zone!=client.TerritoryType ||
                   stamp!=Interlocked.Read(ref lastInventoryChange))
                {
                    dutyObservation.Unavailable();
                    return false;
                }
                int count=book.Count;
                if(!dutyObservation.Accept(character,zone,conditionId,stamp,now,found,book))return false;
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
