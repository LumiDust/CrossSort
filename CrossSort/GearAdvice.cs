using Lumina.Excel.Sheets;

namespace CrossSort;

internal sealed record GearLeve(uint Id,string Name,string Crafter,int Level,string Issuer,
    int Amount,int Rounds,int Cost);
internal sealed record CabinetEntry(uint Row,string Category);
internal sealed record GearUse(uint Id,string Name,string Job,CabinetEntry? Cabinet,List<GearLeve> Leves)
{
    // Illustrate one standard combat job rather than implying every class
    // allowed to equip a piece is necessarily eligible to open that coffer.
    private static readonly string[] Jobs=["骑士","战士","暗黑骑士","绝枪战士","龙骑士","武僧","忍者","武士",
        "钐镰客","蝰蛇剑士","吟游诗人","机工士","舞者","白魔法师","学者","占星术士","贤者","黑魔法师","召唤师","赤魔法师","绘灵法师"];
    // Base classes and their jobs can share an experience bar.
    internal static bool Unlocked(int level,bool current,bool questComplete)=>level>0 && (current || questComplete);
    public string? OpeningJob {get;}=Jobs.Intersect(Job.Split(' ',StringSplitOptions.RemoveEmptyEntries)).FirstOrDefault();
}
internal sealed record GearAdvice(uint Id,bool Box,bool ByJob,int Known,string Description,GearUse[] Uses)
{
    public int Storable=>Uses.Count(x=>x.Cabinet!=null);
    public int Deliverable=>Uses.Count(x=>x.Leves.Count>0);
    public bool Matches(string query)=>Uses.Any(x=>x.Name.Contains(query,StringComparison.OrdinalIgnoreCase)
        || x.Job.Contains(query) || x.Leves.Any(l=>l.Crafter.Contains(query)||l.Name.Contains(query)||l.Issuer.Contains(query)));
}

// Immutable item eligibility. Character storage state and inventory counts stay outside this index.
internal sealed class GearIndex
{
    private readonly Dictionary<uint,List<GearLeve>> deliveries=new();
    private readonly Dictionary<uint,CabinetEntry> cabinet=new();
    private readonly Dictionary<uint,(int Count,uint[] Candidates)> links=new();
    private readonly Dictionary<uint,GearAdvice> details=new();
    private readonly Func<uint,Item?> lookup;

    internal GearIndex(IEnumerable<CraftLeve> crafts,IEnumerable<Cabinet> cupboards,Func<uint,Item?> lookup)
    {
        this.lookup=lookup;
        foreach(var row in crafts)
        {
            if(row.Leve.RowId==0 || row.Leve.ValueNullable is not {} leve || leve.Name.IsEmpty)continue;
            var job=leve.ClassJobCategory.Value.Name.ToString();
            if(job=="" || job=="捕鱼人")continue;
            // Large-scale requests can repeat the same item in multiple slots.
            Dictionary<uint,int> required=new();
            for(int i=0;i<row.Item.Count;i++)
            {
                uint id=row.Item[i].RowId;
                if(id!=0 && row.ItemCount[i]>0)required[id]=required.GetValueOrDefault(id)+row.ItemCount[i];
            }
            foreach(var (id,amount) in required)
            {
                if(!deliveries.TryGetValue(id,out var tasks))deliveries[id]=tasks=[];
                tasks.Add(new(leve.RowId,leve.Name.ToString(),job,leve.ClassJobLevel,
                    leve.PlaceNameIssued.Value.Name.ToString(),amount,row.Repeats+1,leve.AllowanceCost));
            }
        }
        foreach(var row in cupboards)
        {
            if(row.Item.RowId==0)continue;
            var category=row.Category.ValueNullable?.Category.ValueNullable?.Text.ToString()??"";
            var sub=row.SubCategory.ValueNullable?.Name.ToString()??"";
            cabinet[row.Item.RowId]=new(row.RowId,string.Join(" · ",new[]{category,sub}.Where(x=>x!="").Distinct()));
        }
        // Item IDs only. Column two counts known outcomes, not guaranteed drops.
        // Remaining columns are candidates, always rechecked against the current CN sheets.
        using var reader=new StreamReader(typeof(GearIndex).Assembly.GetManifestResourceStream("CrossSort.CofferHints")!);
        while(reader.ReadLine() is {} line)
        {
            var ids=line.Split(',').Select(uint.Parse).ToArray();
            links.Add(ids[0],(checked((int)ids[1]),ids[2..]));
        }
    }

    public static bool Candidate(ItemFacts f)=>f.Equippable || f.GearBox &&
        (f.Name.Contains('箱') || f.Name.Contains("武具"));
    public static string Wiki(string name)=>"https://ff14.huijiwiki.com/wiki/物品:"+Uri.EscapeDataString(name);
    internal GearAdvice Get(uint id)
    {
        if(details.TryGetValue(id,out var result))return result;
        bool box=links.TryGetValue(id,out var link);
        var source=lookup(id);
        box|=source?.EquipSlotCategory.RowId==0;
        string description=box?source?.Description.ToString()??"":"";
        bool byJob=box && description.Contains("相应职业");
        List<GearUse> uses=[];
        foreach(var itemId in box?link.Candidates??[]:[id])
        {
            var entry=cabinet.GetValueOrDefault(itemId);
            var tasks=deliveries.GetValueOrDefault(itemId);
            if(entry==null && tasks==null)continue;
            if(lookup(itemId) is not {} item || item.EquipSlotCategory.RowId==0 || item.Name.IsEmpty)continue;
            var job=byJob?item.ClassJobCategory.Value.Name.ToString():"";
            uses.Add(new(itemId,item.Name.ToString(),job,entry,tasks??[]));
        }
        return details[id]=new(id,box,byJob,box?link.Count:1,description,uses.ToArray());
    }
}
