using System.Buffers.Binary;

namespace CrossSort;

public sealed class ClassRule
{
    public string Name {get;set;}="";
    public bool Enabled {get;set;}=true;
    public bool Preset {get;set;}=true;
    public bool All {get;set;}
    public bool Dyes {get;set;}
    public bool Glamour {get;set;}
    public bool Purple {get;set;}
    public bool Ultimate {get;set;}
    public bool Shop {get;set;}
    public bool Weapons {get;set;}
    public HashSet<int> Types {get;set;}=[];
    public HashSet<int> Subs {get;set;}=[];
    public HashSet<uint> Excluded {get;set;}=[];
    public string Contains {get;set;}="";
    public string Without {get;set;}="";
    public int Grade {get;set;}
    public int MaxLevel {get;set;}
    public int MaxItemLevel {get;set;}
    public int Trade {get;set;}

    internal bool Matches(ItemFacts f,bool hq,bool builtin)
    {
        if(!Enabled || Excluded.Contains(f.Id))return false;
        if(!(All || Preset && builtin || Dyes && f.Dye || Glamour && f.Glamour ||
            Purple && f.Purple || Ultimate && f.Ultimate ||
            Shop && f.Shop || Weapons && f.Weapon || Types.Contains(f.Category) ||
            f.Sub!=0 && Subs.Contains(f.Sub)))return false;
        return (Grade==0 || Grade==(hq?1:2)) && (Trade==0 || Trade==(f.Untradable?2:1)) &&
            (MaxLevel<=0 || f.Equippable && f.Level<=MaxLevel) &&
            (MaxItemLevel<=0 || f.ItemLevel<=MaxItemLevel) &&
            (string.IsNullOrWhiteSpace(Contains) || f.Name.Contains(Contains.Trim(),StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(Without) || !f.Name.Contains(Without.Trim(),StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed record ItemFacts(uint Id,string Name,uint Icon,int Limit,bool Unique,int Category,
    int Level,int ItemLevel,bool Equippable,int Rarity,bool Untradable,int NqMask,int HqMask,int Sub,
    int SortCategory=0,int JobCategory=0)
{
    private static readonly Dictionary<int,string> SubNames=Groups.Subtypes.ToDictionary(s=>s.Id,s=>s.Name);
    private static readonly Dictionary<int,string> CategoryNames=Groups.Categories.ToDictionary(c=>c.Id,c=>c.Name);
    public string FamilyName=>SubNames.GetValueOrDefault(Sub)??CategoryNames.GetValueOrDefault(Category)??"未识别类别";
    public bool Dye=>Category==55 && Name.EndsWith("染剂",StringComparison.Ordinal);
    public bool GearBox=>Sub==Groups.GearBoxSub;
    // The coffer's own item level can differ from the equipment it contains.
    public int BoxLevel
    {
        get
        {
            int marker=Name.LastIndexOf("品级",StringComparison.Ordinal);
            if(marker<0)return int.MaxValue;
            var digits=Name.AsSpan(marker+2).TrimStart();
            int n=0;
            while(n<digits.Length && char.IsAsciiDigit(digits[n]))n++;
            return int.TryParse(digits[..n],out int level)?level:int.MaxValue;
        }
    }
    public bool Weapon=>Equippable && Groups.Weapons.Contains(Category);
    public bool Purple=>Weapon && Rarity==4;
    public bool Ultimate=>Weapon && (Name.StartsWith("绝境",StringComparison.Ordinal)
        || Name.EndsWith("·究极",StringComparison.Ordinal));
    public bool Glamour=>Weapon && (Name.Contains("复制品") || Name.EndsWith("之幻梦",StringComparison.Ordinal)
        || ItemLevel==1 && Rarity>=2);
    public bool Shop=>Equippable && Category is >=34 and <=38 && Groups.ShopClothes.Contains(Id);
    public static (int Nq,int Hq,int Sub) Lookup(byte[] index,uint id)
    {
        if(id>=index.Length/5)return default;
        var row=index.AsSpan((int)id*5,5);
        return (BinaryPrimitives.ReadUInt16LittleEndian(row),BinaryPrimitives.ReadUInt16LittleEndian(row[2..]),row[4]);
    }
}

public sealed partial class Options
{
    public Dictionary<int,ClassRule> Classes {get;set;}=new();
    public Dictionary<uint,int> ItemGroups {get;set;}=new();
    internal static bool Builtin(int id)=>id>0 && id<Groups.Names.Length;
    internal void Normalize()
    {
        ProtectedGear??=[];
        NoBag??=[];
        NoBagTargets??=new();
        foreach(var (id,target) in NoBagTargets.ToArray())
            if(!NoBag.Contains(id) || string.IsNullOrWhiteSpace(target) || target is "bag" or "auto")NoBagTargets.Remove(id);
        foreach(var id in NoBag){Rules.Remove(id);Handy.Remove(id);}
        if(!InlineNoteMigrated)
        {
            if(NotebookPosition is NotePosition.Auto or NotePosition.Summary)NotebookPosition=NotePosition.Inline;
            InlineNoteMigrated=true;
        }
        Priority=Priority.Concat(Enumerable.Range(1,Groups.Names.Length-1)).Concat(Classes.Keys)
            .Where(i=>Builtin(i) || i>=1000 && Classes.ContainsKey(i)).Distinct().ToList();
        foreach(int id in Priority)Classes.TryAdd(id,new());
        NormalizeRouting();
        foreach(var id in ItemGroups.Keys.Where(id=>!Priority.Contains(ItemGroups[id])).ToArray())ItemGroups.Remove(id);
    }
    internal string GroupName(int group)=>
        Classes.TryGetValue(group,out var rule) && !string.IsNullOrWhiteSpace(rule.Name)
            ?rule.Name.Trim():Builtin(group)?Groups.Names[group]:group==0?"未分组":"自定义组 "+group;
    internal int AddClass(ClassRule rule,string destination)
    {
        int id=1000;
        while(Classes.ContainsKey(id))id++;
        Classes.Add(id,rule);Priority.Insert(0,id);Routes[id]=destination;
        return id;
    }
    internal void RemoveClass(int group)
    {
        if(Builtin(group))Classes[group]=new();
        else {Priority.Remove(group);Classes.Remove(group);Routes.Remove(group);Overflow.Remove(group);RouteModes.Remove(group);}
        foreach(var id in ItemGroups.Keys.Where(id=>ItemGroups[id]==group).ToArray())ItemGroups.Remove(id);
    }
    internal void AssignItem(uint id,int group)
    {
        if(group==0){ItemGroups.Remove(id);return;}
        if(!Classes.TryGetValue(group,out var r))return;
        r.Excluded.Remove(id);ItemGroups[id]=group;
    }
    internal void ExcludeItem(uint id,int group)
    {
        if(ItemGroups.GetValueOrDefault(id)==group)ItemGroups.Remove(id);
        Classes[group].Excluded.Add(id);
    }
    internal bool MatchesGroup(int id,ItemFacts item,bool hq)
    {
        int mask=hq?item.HqMask:item.NqMask;
        bool builtin=Builtin(id) && (mask & (1<<(id-1)))!=0;
        return Classes.TryGetValue(id,out var rule)?rule.Matches(item,hq,builtin):builtin;
    }
    internal int Classify(ItemFacts item,bool hq)
    {
        if(ItemGroups.TryGetValue(item.Id,out int forced) && Classes.TryGetValue(forced,out var r)
           && r.Enabled && !r.Excluded.Contains(item.Id))return forced;
        foreach(int id in Priority)if(MatchesGroup(id,item,hq))return id;
        return 0;
    }
}
