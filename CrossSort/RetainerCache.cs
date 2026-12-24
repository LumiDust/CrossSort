using System.Text.Json;

namespace CrossSort;

// Cached rows are lookup hints. They cannot satisfy a live inventory gate.
internal sealed class RetainerCache(string directory,ulong owner)
{
    private const int Format=1;
    private sealed record ListSnapshot(ulong Owner,Dictionary<string,string> Names);
    private static bool ValidNames(Dictionary<string,string>? names)=>names is {Count:>0 and <=10} &&
        names.All(p=>ulong.TryParse(p.Key,out var id) && id!=0 && id.ToString()==p.Key &&
            !string.IsNullOrWhiteSpace(p.Value) && p.Value.Length<=64 && !p.Value.Any(char.IsControl));
    internal IReadOnlyDictionary<string,string> Roster {get;private set;}=new Dictionary<string,string>();
    internal void SaveRoster(Dictionary<string,string> names)
    {
        if(owner==0 || !ValidNames(names) || Roster.SequenceEqual(names))return;
        Directory.CreateDirectory(Folder);
        string file=Path.Combine(Folder,"roster.json");
        File.WriteAllBytes(file+".tmp",JsonSerializer.SerializeToUtf8Bytes(new ListSnapshot(owner,names)));
        File.Move(file+".tmp",file,true);
        Roster=new Dictionary<string,string>(names);
    }
    private sealed record Slot(int Position,uint Id,int Count,bool Hq,bool Locked,bool Unique);
    private sealed record Snapshot(ulong Owner,int Version,ulong Id,string Name,DateTimeOffset ReadAt,Slot[] Items);
    private readonly Dictionary<string,Store> rows=new();
    internal IReadOnlyDictionary<string,Store> Rows=>rows;
    private string Folder=>Path.Combine(directory,"retainers",owner.ToString());
    private string FileName(ulong id)=>Path.Combine(Folder,id==0?"bird.json":id+".json");

    internal int Load()
    {
        rows.Clear();Roster=new Dictionary<string,string>();
        if(owner==0 || !Directory.Exists(Folder))return 0;
        int skipped=0;
        foreach(var file in Directory.EnumerateFiles(Folder,"*.json").Take(64))
        {
            try
            {
                if(new FileInfo(file).Length>65536)throw new InvalidDataException();
                if(Path.GetFileName(file)=="roster.json")
                {
                    var list=JsonSerializer.Deserialize<ListSnapshot>(File.ReadAllBytes(file));
                    if(list==null || list.Owner!=owner || !ValidNames(list.Names))throw new InvalidDataException();
                    Roster=list.Names;
                    continue;
                }
                var s=JsonSerializer.Deserialize<Snapshot>(File.ReadAllBytes(file));
                bool bird=s is {Id:0,Version:2};
                int capacity=bird?70:175;
                if(s==null || s.Owner!=owner || (!bird && (s.Version!=Format || s.Id==0)) || FileName(s.Id)!=file ||
                    string.IsNullOrWhiteSpace(s.Name) || s.Name.Length>64 || s.Name.Any(char.IsControl) ||
                    s.ReadAt==default || s.ReadAt>DateTimeOffset.Now.AddMinutes(5) || s.Items==null || s.Items.Length>capacity)
                    throw new InvalidDataException();
                Stack?[] slots=new Stack?[capacity];
                foreach(var item in s.Items)
                {
                    if(item==null || item.Position<0 || item.Position>=capacity || slots[item.Position]!=null ||
                       item.Id is 0 or >1000000 || item.Count is <1 or >99999)throw new InvalidDataException();
                    slots[item.Position]=new(item.Id,item.Hq,item.Count,item.Count,0,item.Locked,item.Unique);
                }
                string key=bird?"bird":s.Id.ToString();
                rows[key]=new(key,s.Name,slots,s.ReadAt.LocalDateTime){Cached=true};
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {skipped++;}
        }
        return skipped;
    }

    internal void Save(Store live)
    {
        bool bird=live.Key=="bird";
        ulong id=0;
        if(owner==0 || live.Cached || live.Slots.Length!=(bird?70:175) || string.IsNullOrWhiteSpace(live.Name) ||
            !bird && (!ulong.TryParse(live.Key,out id) || id==0 || id.ToString()!=live.Key))
            throw new InvalidDataException("仓库身份或库存不完整。");
        var items=new List<Slot>();
        for(int i=0;i<live.Slots.Length;i++)
            if(live.Slots[i] is {} x)items.Add(new(i,x.Id,x.Count,x.Hq,x.Locked,x.Unique));
        var value=new Snapshot(owner,bird?2:Format,id,live.Name,live.Time,items.ToArray());
        Directory.CreateDirectory(Folder);
        string file=FileName(id);
        File.WriteAllBytes(file+".tmp",JsonSerializer.SerializeToUtf8Bytes(value));
        File.Move(file+".tmp",file,true);
        rows[live.Key]=live with{Cached=true};
    }

    // Prefer the game roster when available. Before the bell has populated it
    // the character's own archive is enough to show locations, never to move.
    internal static IEnumerable<Store> Lookup(IReadOnlyDictionary<string,Store> live,
        IReadOnlyDictionary<string,string> roster,IReadOnlyDictionary<string,Store> archive)
    {
        if(live.TryGetValue("bag",out var bag))yield return bag;
        var keys=roster.Count>0?roster.Keys:archive.Keys.Where(k=>k!="bird");
        foreach(var key in keys)
        {
            var row=live.GetValueOrDefault(key)??archive.GetValueOrDefault(key);
            if(row!=null)yield return row with{Name=roster.GetValueOrDefault(key)??row.Name};
        }
        if((live.GetValueOrDefault("bird")??archive.GetValueOrDefault("bird")) is {} bird)yield return bird;
    }
}
