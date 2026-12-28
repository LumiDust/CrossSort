using System.Buffers.Binary;

namespace CrossSort;

public sealed class ClassRule
{
    public string Name {get;set;}="";
    public bool Enabled {get;set;}=true;
    public int Parent {get;set;}
    public bool UseChildren {get;set;}=true;
    public bool FollowParent {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AfterPreset {get;set;}
    // Rules created from a suggestion must also respect later manual edits,
    // including for items which weren't owned when the suggestion was made.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RespectManual {get;set;}
    // A placement preference only. It never changes classification priority.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReserveSpace {get;set;}
    public HashSet<string> Branches {get;set;}=[];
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

    internal bool FilterParent=>Parent!=0 && !All && !Dyes && !Glamour && !Purple && !Ultimate && !Shop && !Weapons &&
        Types.Count+Subs.Count+Branches.Count==0 && (Grade!=0 || Trade!=0 || MaxLevel>0 || MaxItemLevel>0 ||
        !string.IsNullOrWhiteSpace(Contains) || !string.IsNullOrWhiteSpace(Without));
    internal bool Matches(ItemFacts f,bool hq,bool builtin,bool scopedPreset=false)
    {
        if(!Enabled || Excluded.Contains(f.Id))return false;
        if(!(All || Preset && builtin || Dyes && f.Dye || Glamour && f.Glamour ||
            Purple && f.Purple || Ultimate && f.Ultimate ||
            Shop && f.Shop || Weapons && f.Weapon || Types.Contains(f.Category) ||
            f.Sub!=0 && Subs.Contains(f.Sub) || f.Form!=0 && Subs.Contains(f.Form) || !scopedPreset && FilterParent))
        {
            bool covered=false;
            foreach(string key in Branches)
                if(ClassSource.Branches.TryGetValue(key,out var source) && source.Covers(f)){covered=true;break;}
            if(!covered)return false;
        }
        return (Grade==0 || Grade==(hq?1:2)) && (Trade==0 || Trade==(f.Untradable?2:1)) &&
            (MaxLevel<=0 || f.Equippable && f.Level<=MaxLevel) &&
            (MaxItemLevel<=0 || f.ItemLevel<=MaxItemLevel) &&
            (string.IsNullOrWhiteSpace(Contains) || f.Name.Contains(Contains.Trim(),StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(Without) || !f.Name.Contains(Without.Trim(),StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed record ItemFacts(uint Id,string Name,uint Icon,int Limit,bool Unique,int Category,
    int Level,int ItemLevel,bool Equippable,int Rarity,bool Untradable,int NqMask,int HqMask,int Sub,
    int SortCategory=0,int JobCategory=0,int Form=0,int LiveGroup=0,string Evidence="",bool Review=false)
{
    private static readonly Dictionary<int,string> SubNames=Groups.Subtypes.ToDictionary(s=>s.Id,s=>s.Name);
    private static readonly Dictionary<int,int> SharedFamilies=Groups.Subtypes.Where(s=>s.Parent<0).ToDictionary(s=>s.Id,s=>s.Parent);
    private static readonly Dictionary<int,string> CategoryNames=Groups.Categories.ToDictionary(c=>c.Id,c=>c.Name);
    // A helmet and a sword from the same source share a storage family.
    // Native category filters still use the real game category.
    public int FamilyCategory=>SharedFamilies.GetValueOrDefault(Sub,Category);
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
    public bool Ultimate=>Weapon && Sub==Groups.UltimateSub;
    public bool Glamour=>Weapon && (Name.Contains("复制品") || Name.EndsWith("之幻梦",StringComparison.Ordinal)
        || ItemLevel==1 && Rarity>=2);
    public bool Shop=>Equippable && Category is >=34 and <=38 && Groups.ShopClothes.Contains(Id);
    public static (int Nq,int Hq,int Sub,int Form) Lookup(byte[] index,uint id)
    {
        if(id>=index.Length/Groups.RowSize)return default;
        var row=index.AsSpan((int)id*Groups.RowSize,Groups.RowSize);
        return (BinaryPrimitives.ReadUInt16LittleEndian(row),BinaryPrimitives.ReadUInt16LittleEndian(row[2..]),row[4],row[5]);
    }
}

public sealed partial class Options
{
    public Dictionary<int,ClassRule> Classes {get;set;}=new();
    public Dictionary<uint,int> ItemGroups {get;set;}=new();
    internal static bool Builtin(int id)=>id>0 && id<Groups.Names.Length;
    internal void Normalize()
    {
        NormalizeKits();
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
        bool tree=InitialGroups.HasTree(this);
        // Older trees already have sword, shield etc. Add the new series
        // ahead of those general matches, retaining all existing sibling order.
        if(tree && !Classes.ContainsKey(RelicWeapons.OriginalGroup))
        {
            int first=Priority.FindIndex(i=>ParentOf(i)==152 && i<1000);
            if(first>=0)Priority.InsertRange(first,[RelicWeapons.OriginalGroup,RelicWeapons.ReplicaGroup]);
        }
        IEnumerable<int> builtins=tree?InitialGroups.Nodes.Keys:Enumerable.Range(1,Groups.Names.Length-1);
        Priority=Priority.Concat(builtins).Concat(Classes.Keys)
            .Where(i=>Builtin(i) || tree && InitialGroups.Known(i) || i>=1000 && Classes.ContainsKey(i)).Distinct().ToList();
        foreach(int id in Priority)
            if(!Classes.ContainsKey(id))Classes[id]=new(){FollowParent=tree && InitialGroups.Nodes[id].Parent!=0};
        NormalizeTree();
        NormalizeRouting();
        foreach(var id in ItemGroups.Keys.Where(id=>!Priority.Contains(ItemGroups[id])).ToArray())ItemGroups.Remove(id);
    }
    internal string GroupName(int group)=>
        Classes.TryGetValue(group,out var rule) && !string.IsNullOrWhiteSpace(rule.Name)
            ?rule.Name.Trim():InitialGroups.Nodes.TryGetValue(group,out var node)?node.Name:group==0?"未分组":"自定义组 "+group;
    internal int AddClass(ClassRule rule,string destination)
    {
        if(Depth(rule.Parent)>=MaxDepth)throw new InvalidOperationException("上级分类不存在或层级过深。");
        if(rule.Parent==0)rule.FollowParent=false;
        int id=1000;
        while(Classes.ContainsKey(id))id++;
        Classes.Add(id,rule);Priority.Insert(0,id);Routes[id]=destination;
        OrderTree();
        return id;
    }
    internal void RemoveClass(int group)
    {
        if(!InitialGroups.Known(group) && Priority.Any(id=>ParentOf(id)==group))return;
        RecommendedRoutes.Remove(group);
        if(InitialGroups.Known(group))Classes[group]=new(){Parent=ParentOf(group),FollowParent=Classes[group].FollowParent};
        else {Priority.Remove(group);Classes.Remove(group);Routes.Remove(group);Overflow.Remove(group);RouteModes.Remove(group);AvoidStores.Remove(group);}
        OrderTree();
        foreach(var id in ItemGroups.Keys.Where(id=>ItemGroups[id]==group).ToArray())ItemGroups.Remove(id);
    }
    internal void AssignItem(uint id,int group)
    {
        if(group==0){ItemGroups.Remove(id);return;}
        if(!Classes.TryGetValue(group,out var r))return;
        r.Excluded.Remove(id);ItemGroups[id]=group;
    }
    // One explicit item binding, shared by both grades and all stores.
    // A supplementary group still observes the normal preset-first policy.
    internal IEnumerable<int> CustomGroups()=>Priority.Where(g=>g>=1000 && Classes.ContainsKey(g));
    internal int BindCustomItems(IEnumerable<uint> ids,int group)
    {
        if(group!=0 && (group<1000 || !Classes.ContainsKey(group) || !Active(group)))return 0;
        int changed=0;
        foreach(uint id in ids.Distinct().ToArray())
        {
            int prior=ItemGroups.GetValueOrDefault(id);
            if(id==0 || (group==0?prior<1000:prior==group && !Classes[group].Excluded.Contains(id)))continue;
            AssignItem(id,group);
            changed++;
        }
        return changed;
    }
    internal void ExcludeItem(uint id,int group)
    {
        if(ItemGroups.GetValueOrDefault(id)==group)ItemGroups.Remove(id);
        Classes[group].Excluded.Add(id);
    }
    internal bool MatchesGroup(int id,ItemFacts item,bool hq)
    {
        bool builtin=InitialGroups.Nodes.TryGetValue(id,out var node) && node.Match(item,hq);
        if(!Classes.TryGetValue(id,out var rule))return builtin;
        if(!rule.Matches(item,hq,builtin,rule.Preset && node!=null))return false;
        if(id>=1000 && rule.RespectManual)
        {
            if(ItemGroups.ContainsKey(item.Id) || ItemHomes.ContainsKey(item.Id) || NoBag.Contains(item.Id) ||
                Rules.ContainsKey(item.Id) || Handy.Contains(item.Id))return false;
            var preset=PresetMatch(item,hq);
            if(preset!=0 && (AvoidStores.ContainsKey(RouteOwner(preset)) ||
                !rule.AfterPreset && ManualRoute(preset)))return false;
        }
        return rule.Parent==0 ||
            Classes[rule.Parent].UseChildren && MatchesGroup(rule.Parent,item,hq);
    }
    internal int Classify(ItemFacts item,bool hq)
    {
        if(ItemGroups.TryGetValue(item.Id,out int forced) && Classes.TryGetValue(forced,out var r)
           && Active(forced) && !r.Excluded.Contains(item.Id))
        {
            if(forced>=1000 && r.AfterPreset)
            {
                int original=PresetMatch(item,hq);
                if(original!=0)return original;
            }
            return forced;
        }
        // Give a user-defined exception precedence even if its parent is
        // below a matching preset in the tree. Parent filters still apply.
        int later=0;
        foreach(int id in customIndex??Priority.Where(i=>i>=1000))
        {
            if(!MatchesGroup(id,item,hq))continue;
            // A suggested primary must not bypass an existing manual overflow group.
            if(later!=0 && !Classes[later].RespectManual && Classes[id].RespectManual)continue;
            if(!Classes[id].AfterPreset)return id;
            if(later==0)later=id;
        }
        int preset=PresetMatch(item,hq);
        return preset==0?later:preset;
    }
    private int PresetMatch(ItemFacts item,bool hq)
    {
        if(childIndex!=null)return MatchBranch(0,item,hq);
        foreach(int id in Priority)if(id<1000 && MatchesGroup(id,item,hq))return id;
        return 0;
    }

    // Supplementary groups are per item and quality, not extra warehouses
    // for every member of a preset. A forced item classification wins.
    internal IEnumerable<string> Supplements(Stack item,ItemFacts? facts)
    {
        foreach(int id in SupplementGroups(item,facts))
            foreach(var key in Destinations(id))
                if(!Avoids(item.Group,key) && !Assigned(item.Group,key))yield return key;
    }
    internal IEnumerable<int> SupplementGroups(Stack item,ItemFacts? facts)
    {
        if(facts==null || item.Group>=1000 && Classes.GetValueOrDefault(item.Group)?.AfterPreset!=true)yield break;
        if(ItemGroups.TryGetValue(item.Id,out int forced) && Classes.TryGetValue(forced,out var rule) &&
            Active(forced) && !rule.Excluded.Contains(item.Id))
        {
            if(forced!=item.Group && forced>=1000 && rule.AfterPreset)yield return forced;
            yield break;
        }
        foreach(int id in customIndex??Priority.Where(i=>i>=1000))
        {
            if(id==item.Group || !Classes[id].AfterPreset || !MatchesGroup(id,facts,item.Hq))continue;
            yield return id;
        }
    }
    // Check a parent once. Unrelated branches never scan their hundreds of leaves.
    private int MatchBranch(int parent,ItemFacts item,bool hq)
    {
        if(!childIndex!.TryGetValue(parent,out var children))return 0;
        foreach(int id in children)
        {
            if(id>=1000)continue;
            var rule=Classes[id];
            var node=rule.Preset?InitialGroups.Nodes.GetValueOrDefault(id):null;
            if(!rule.Matches(item,hq,node!=null && node.Match(item,hq),node!=null))continue;
            int child=rule.UseChildren?MatchBranch(id,item,hq):0;
            return child!=0?child:id;
        }
        return 0;
    }
}
