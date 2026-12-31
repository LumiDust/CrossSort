using Dalamud.Game.ClientState.Conditions;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private CollectionBook? collectionBook;
    private long nextCollectionPoll,nextCollectionSave;
    private string collectionWarning="";
    private readonly EquipmentSightings collectionEquipment=new();
    private int seenEvents,seenRevision;
    private StockEvent? lastSeenEvent;
    private DresserSnapshot? seenDresser;
    private DateTimeOffset? seenCabinet;
    private CollectionIndex? galleryIndex;
    private (StockIndex Stock,bool ReadyForUse,bool Stale,DresserSnapshot? Dresser,bool Live,DateTimeOffset? Cabinet,bool Ready)? galleryKey;
    private readonly List<WeaponEntry> galleryWeapons=[];
    private IEnumerator<Item>? galleryReader;
    private bool galleryLoaded;
    private WeaponTrack[] galleryTracks=[];
    private uint[]? armoireItems;
    private uint[] ArmoireItems=>armoireItems??=data.GetExcelSheet<Cabinet>().Select(c=>c.Item.RowId)
        .Where(i=>i!=0).Distinct().ToArray();

    private bool GalleryReady=>!demo && character!=0 && player.ContentId==character && client.IsLoggedIn &&
        !condition.Any(ConditionFlag.LoggingOut,ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51);

    private void ResetCollection(bool example)
    {
        SaveCollection();
        dutyObservation.Reset();
        dutyRows=null;
        collectionBook=null;collectionWarning="";seenEvents=0;seenRevision=-1;
        lastSeenEvent=null;galleryMatches=null;roomMatches=null;
        seenDresser=null;seenCabinet=null;galleryIndex=null;galleryKey=null;
        nextCollectionPoll=nextCollectionSave=0;collectionEquipment.Observe(null,null);
        SelectGalleryTab(0);
        if(example || character==0)return;
        try
        {
            var book=new CollectionBook(pi.ConfigDirectory.FullName,character);
            book.Load();
            collectionBook=book;
        }
        catch(Exception ex)
        {
            collectionWarning="历史收藏读取失败，已保留原文件。当前只显示位置。";
            log.Warning(ex,collectionWarning);
        }
    }

    private void SaveCollection()
    {
        if(collectionBook is not {Dirty:true} book)return;
        try{book.Save();collectionWarning="";}
        catch(Exception ex)
        {
            if(collectionWarning=="")log.Warning(ex,"CrossSort 收藏记录暂存内存");
            collectionWarning="收藏记录暂存在内存，稍后重试保存。";
        }
    }

    // Only import positive evidence, never totals inferred from recipes, class
    // unlocks, storage preferences, gearsets, or a projected inventory layout.
    private void RecordGear(IEnumerable<uint> ids)
    {
        if(collectionBook==null)return;
        var sheet=data.GetExcelSheet<Item>();
        collectionBook.Record(ids.Where(id=>!collectionBook.Has(id) && sheet.GetRowOrDefault(id) is {} row &&
            row.EquipSlotCategory.RowId!=0));
    }
    private void CollectionPulse(long now)
    {
        if(now<nextCollectionPoll)return;
        nextCollectionPoll=now+((opened && section is GalleryPage or 6)?1200:5000);
        try
        {
            int known=collectionBook?.Count??0;
            bool read=TryReadCollectionEquipment(out var current);
            if(collectionEquipment.Observe(read?current:null,collectionBook))galleryIndex=null;
            if(read && !collectionEquipment.Ready)nextCollectionPoll=now+250;
            RecordKnownGear();
            if(collectionBook?.Count>known)galleryMatches=null;
            if(now>=nextCollectionSave){nextCollectionSave=now+10000;SaveCollection();}
        }
        catch(Exception ex)
        {
            collectionEquipment.Observe(null,null);galleryIndex=null;
            nextCollectionPoll=now+15000;
            log.Warning(ex,"CrossSort 暂缓同步收藏记录");
        }
    }
    private void RecordKnownGear()
    {
        if(journal is {} j && j.Owner==character && j.Revision!=seenRevision)
        {
            RecordGear(j.Latest.Values.SelectMany(s=>s.Items).Where(x=>x.Count>0).Select(x=>x.Id));
            // The journal occasionally trims its oldest rows.
            bool contiguous=seenEvents>0 && seenEvents<=j.Events.Count &&
                ReferenceEquals(lastSeenEvent,j.Events[seenEvents-1]);
            RecordGear(j.Events.Skip(contiguous?seenEvents:0)
                .Where(e=>e.Before>0 || e.After>0).Select(e=>e.Id));
            seenEvents=j.Events.Count;seenRevision=j.Revision;lastSeenEvent=j.Events.LastOrDefault();
        }
        RecordCabinets();
    }
    private void RecordCabinets()
    {
        if(DresserData is {} d && d!=seenDresser)
        {
            collectionBook?.Record(d.Items.Select(x=>x.Id));
            seenDresser=d;
        }
        if(cabinetCache is {ReadAt:{} stamp} c && stamp!=seenCabinet)
        {
            collectionBook?.Record(c.Stored);
            seenCabinet=stamp;
        }
    }
    private CollectionIndex GalleryInventory()
    {
        bool ready=GalleryReady;
        var key=(stockIndex,ready,requiresRead,Dresser:ready?DresserData:null,Live:ready && DresserLive,
            Cabinet:ready?cabinetCache?.ReadAt:null,Ready:ready && cabinetReady);
        if(galleryIndex!=null && galleryKey==key)return galleryIndex;
        if(ready)
        {
            RecordCabinets();
            RecordGear(stockIndex.ById.Keys);
        }
        galleryKey=key;refreshResults=true;
        return galleryIndex=new(stockIndex,requiresRead,ready?collectionEquipment.Items:[],key.Dresser,key.Live,
            ready?cabinetCache?.Stored??[]:[],key.Ready,ready?collectionBook:null);
    }

    private bool ReadWeaponCatalog()
    {
        if(galleryLoaded)return true;
        galleryReader??=data.GetExcelSheet<Item>().AsEnumerable().GetEnumerator();
        for(int i=0;i<1150;i++)
        {
            if(!galleryReader.MoveNext())
            {
                galleryReader.Dispose();galleryReader=null;
                galleryTracks=WeaponTrack.Group(galleryWeapons);
                return galleryLoaded=true;
            }
            var row=galleryReader.Current;
            if(row.RowId==0 || row.Icon==0 || row.EquipSlotCategory.RowId==0)continue;
            int category=(int)row.ItemUICategory.RowId;
            if(!Groups.Weapons.Contains(category) && category is not (>=12 and <=32))continue;
            if(WeaponCatalog.Identify(row,Info(row.RowId)) is {} weapon)galleryWeapons.Add(weapon);
        }
        return false;
    }
}
