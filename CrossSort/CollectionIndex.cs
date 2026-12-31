using System.IO;
using System.Text.Json;

namespace CrossSort;

// Positive sightings only. An upgrade consumes its precursor and a replica is
// an independent item. Neither implies that any other item was ever observed.
internal sealed class CollectionBook(string directory,ulong owner)
{
    private sealed record Archive(int Version,ulong Owner,uint[] Items);
    private readonly HashSet<uint> known=[];
    private string FileName=>Path.Combine(directory,"collections",owner+".json");
    internal bool Dirty {get;private set;}
    internal ulong Owner=>owner;
    internal int Count=>known.Count;
    internal bool Has(uint id)=>known.Contains(id);
    internal void Record(IEnumerable<uint> ids)
    {
        if(owner==0)return;
        foreach(uint id in ids)
            if(id is >0 and <500000 && known.Add(id))Dirty=true;
    }
    internal void Load()
    {
        if(owner==0 || !File.Exists(FileName))return;
        if(new FileInfo(FileName).Length>4000000)throw new InvalidDataException();
        var archive=JsonSerializer.Deserialize<Archive>(File.ReadAllBytes(FileName));
        if(archive is not {Version:1,Items:{Length:<500000}} || archive.Owner!=owner ||
           archive.Items.Any(i=>i is 0 or >=500000))throw new InvalidDataException();
        known.UnionWith(archive.Items);
    }
    internal void Save()
    {
        if(!Dirty || owner==0)return;
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllBytes(FileName+".tmp",JsonSerializer.SerializeToUtf8Bytes(new Archive(1,owner,known.Order().ToArray())));
        File.Move(FileName+".tmp",FileName,true);
        Dirty=false;
    }
}

internal sealed class EquipmentSightings
{
    private (uint Id,string Place)[]? observed;
    internal bool Ready {get;private set;}
    internal IReadOnlyList<(uint Id,string Place)> Items=>Ready?observed!:[];
    // Only publish a position or permanent sighting after two matching
    // complete polls. A failed read or scene change breaks the sequence.
    internal bool Observe(IReadOnlyList<(uint Id,string Place)>? current,CollectionBook? book)
    {
        bool previous=Ready;
        Ready=observed!=null && current!=null && current.SequenceEqual(observed);
        if(!Ready)observed=current?.ToArray();
        else if(!previous)book?.Record(Items.Select(x=>x.Id));
        return previous!=Ready;
    }
}

internal enum ExhibitState { Unknown, History, Cached, Located }
internal enum ExhibitSource { Storage, Equipment, Dresser, Cabinet }
internal sealed record ExhibitLocation(ExhibitSource Source,string Label,bool Cached,int Count=1,
    Location? Storage=null,int Slot=-1,uint Outfit=0);

// A display-only index. In particular, no equipped, dresser or armoire item
// can leak into the planner, the shopping list, IPC supply or pickup amounts.
internal sealed class CollectionIndex
{
    private readonly Dictionary<uint,List<ExhibitLocation>> places=[];
    private readonly CollectionBook? book;
    internal DresserSnapshot? Dresser {get;}
    internal IEnumerable<uint> Ids=>places.Keys;
    internal IReadOnlyList<ExhibitLocation> Find(uint id)=>places.TryGetValue(id,out var rows)?rows:[];
    internal bool Multiple(uint id)
    {
        var rows=Find(id);
        return rows.Count>1 || rows.Count==1 && rows[0].Count>1;
    }
    internal ExhibitState State(uint id)
    {
        if(places.TryGetValue(id,out var rows))return rows.Any(x=>!x.Cached)?ExhibitState.Located:ExhibitState.Cached;
        return book?.Has(id)==true?ExhibitState.History:ExhibitState.Unknown;
    }
    internal CollectionIndex(StockIndex stock,bool stale,IEnumerable<(uint Id,string Place)> equipment,
        DresserSnapshot? dresser,bool dresserLive,IReadOnlyList<uint> cabinet,bool cabinetLive,CollectionBook? history)
    {
        book=history;Dresser=dresser;
        void Add(uint id,ExhibitLocation row)
        {
            if(id==0)return;
            if(!places.TryGetValue(id,out var rows))places[id]=rows=[];
            rows.Add(row);
        }
        foreach(var (id,place) in equipment)Add(id,new(ExhibitSource.Equipment,place,false));
        foreach(var (id,locations) in stock.ById)
            foreach(var l in locations)
                Add(id,new(ExhibitSource.Storage,l.Store.Name,stale || l.Store.Cached,l.Item.Count,l,l.Slot));
        if(dresser!=null)
            foreach(var d in dresser.Items)
                Add(d.Id,new(ExhibitSource.Dresser,"投影台",!dresserLive,Slot:d.Slot,Outfit:d.OutfitId));
        foreach(uint id in cabinet)Add(id,new(ExhibitSource.Cabinet,"收藏柜",!cabinetLive));
    }
    internal static bool Matches(ExhibitState state,bool history)=>state is ExhibitState.Located or ExhibitState.Cached ||
        history && state==ExhibitState.History;
}

// One track per job per series. Each hand needs its own evidence before
// counting a paladin pair as complete. Replicas never advance an original.
internal sealed record WeaponTrack(string Series,string Job,WeaponEntry[] Entries)
{
    internal static WeaponTrack[] Group(IEnumerable<WeaponEntry> entries)=>entries
        .GroupBy(e=>(e.Series,e.Job)).Select(g=>new WeaponTrack(g.Key.Series,g.Key.Job,
            g.OrderByDescending(x=>x.Rank).ThenBy(x=>x.Replica).ThenBy(x=>x.Id).ToArray())).ToArray();

    internal WeaponEntry[] Final {get;}=Entries.Where(x=>!x.Replica && x.Rank>0)
        .GroupBy(x=>x.Rank).OrderByDescending(g=>g.Key).FirstOrDefault()?.ToArray()??[];
    internal bool Complete(Func<uint,bool> seen)=>Final is {Length:>0} final && final.All(e=>seen(e.Id));
    internal WeaponEntry Featured(Func<uint,bool> seen)=>
        Entries.FirstOrDefault(e=>!e.Replica && seen(e.Id))??Entries.FirstOrDefault(e=>seen(e.Id))??Entries[0];
}

internal readonly record struct WeaponQuery(string Family,string Series,string Text,int Filter,bool History);
internal sealed record GalleryCardInfo(WeaponTrack Track,WeaponEntry Item,bool Complete,bool Seen,string State);
internal sealed record GallerySeries(string Label,GalleryCardInfo[] Cards,int Complete);
internal sealed class WeaponPage(CollectionIndex index,WeaponQuery query)
{
    internal CollectionIndex Index=>index;
    internal WeaponQuery Query=>query;
    internal GallerySeries[] Groups {get;private set;}=[];
    internal string Summary {get;private set;}="";
    private readonly Dictionary<uint,WeaponTrack> tracks=[];
    private GalleryCardInfo? first;

    internal (WeaponTrack? Track,uint Id) Selection(uint id)=>
        tracks.TryGetValue(id,out var t)?(t,id):(first?.Track,first?.Item.Id??0);

    internal WeaponPage Build(IEnumerable<WeaponTrack> catalog,Func<uint,string> name,Func<uint,bool> protectedGear)
    {
        bool Seen(uint id)=>CollectionIndex.Matches(index.State(id),query.History);
        string term=query.Text.Trim();
        bool byId=uint.TryParse(term,out var exact);
        bool Contains(string text)=>text.Contains(term,StringComparison.OrdinalIgnoreCase);
        bool Match(WeaponEntry e)=>byId?e.Id==exact:Contains(name(e.Id)) || Contains(e.Stage);
        List<GalleryCardInfo> cards=[];
        int copies=0,originals=0,seenCopies=0,seenOriginals=0;
        foreach(var t in catalog)
        {
            if(t.Entries[0].Family!=query.Family || query.Series!="" && t.Series!=query.Series)continue;
            var hit=term==""?null:t.Entries.FirstOrDefault(Match);
            if(term!="" && hit==null && (byId || !Contains(t.Job) && !Contains(t.Series)))continue;
            bool complete=t.Complete(Seen);
            var focus=query.Filter switch
            {
                4=>t.Entries.FirstOrDefault(e=>index.Multiple(e.Id)),
                5=>t.Entries.FirstOrDefault(e=>protectedGear(e.Id)),
                _=>null
            };
            var item=hit??focus??t.Featured(Seen);
            bool found=Seen(item.Id);
            if(query.Filter switch
            {
                1=>!t.Entries.Any(x=>Seen(x.Id)),
                2=>complete,
                3=>!t.Entries.Any(e=>e.Replica && Seen(e.Id)) || t.Entries.Any(e=>!e.Replica && Seen(e.Id)),
                4 or 5=>focus==null,
                _=>false
            })continue;
            foreach(var e in t.Entries)
            {
                tracks[e.Id]=t;
                if(e.Replica){copies++;if(Seen(e.Id))seenCopies++;}
                else{originals++;if(Seen(e.Id))seenOriginals++;}
            }
            string state=complete?"已集齐":!found?(query.History?"未记录":"未定位"):
                item.Replica?"复制品":t.Final.Length>1 && t.Final.Contains(item)?"剑盾未齐":item.Stage;
            cards.Add(new(t,item,complete,found,state));
        }
        first=cards.FirstOrDefault(c=>c.Seen)??cards.FirstOrDefault();
        Groups=cards.GroupBy(c=>c.Track.Series).Select(g=>new GallerySeries(g.Key,g.ToArray(),g.Count(c=>c.Complete))).ToArray();
        Summary=$"最高阶集齐  {cards.Count(c=>c.Complete)} / {cards.Count} 组     本体  {seenOriginals} / {originals}";
        if(copies>0)Summary+=$"     复制品  {seenCopies} / {copies}";
        return this;
    }
}
