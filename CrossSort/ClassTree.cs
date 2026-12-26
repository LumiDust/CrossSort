namespace CrossSort;

// Store stable source keys, never the item IDs currently under a branch.
// The same catalogue powers both the group creator and the rule editor.
internal sealed class ClassSource
{
    public string Name {get;}
    public int Type {get;}
    public int Sub {get;}
    public string Branch {get;}
    public ClassSource[] Children {get;}
    private readonly HashSet<int> types=[],subs=[];
    public ClassSource(string name,string branch="",int type=0,int sub=0,ClassSource[]? children=null)
    {
        Name=name;Branch=branch;Type=type;Sub=sub;Children=children??[];
        if(type!=0)types.Add(type);
        if(sub!=0)subs.Add(sub);
        foreach(var child in Children)
        {
            types.UnionWith(child.types);
            subs.UnionWith(child.subs);
        }
    }
    public bool Covers(ItemFacts f)=>Branch=="gear" && f.Equippable || types.Contains(f.Category) ||
        subs.Contains(f.Sub) || f.Form!=0 && subs.Contains(f.Form);
    public bool Selected(ClassRule r)=>Type!=0?r.Types.Contains(Type):Sub!=0?
        r.Subs.Contains(Sub) || Sub==Groups.UltimateSub && r.Ultimate:r.Branches.Contains(Branch);
    internal bool Checked(ClassRule r)=>Selected(r) ||
        RelicWeapons.Branch(Sub) is {} owner && r.Branches.Contains(owner);
    public void Select(ClassRule r,bool on)
    {
        if(Branch is RelicWeapons.Originals or RelicWeapons.Replicas)
            r.Subs.ExceptWith(subs);
        if(RelicWeapons.Branch(Sub) is {} owner && r.Branches.Remove(owner))
            r.Subs.UnionWith(Branches[owner].subs);
        if(Type!=0){if(on)r.Types.Add(Type);else r.Types.Remove(Type);}
        else if(Sub==Groups.UltimateSub)
        {
            r.Ultimate=on;r.Subs.Remove(Sub);
        }
        else if(Sub!=0)
        {
            if(on)r.Subs.Add(Sub);else r.Subs.Remove(Sub);
        }
        else if(on)r.Branches.Add(Branch);else r.Branches.Remove(Branch);
    }
    public IEnumerable<ClassSource> Nodes()
    {
        yield return this;
        foreach(var child in Children)
            foreach(var node in child.Nodes())yield return node;
    }

    public static readonly ClassSource[] Roots=Build();
    public static readonly Dictionary<string,ClassSource> Branches=Roots.SelectMany(n=>n.Nodes())
        .Where(n=>n.Branch!="").ToDictionary(n=>n.Branch);
    private static ClassSource[] Build()
    {
        var taken=new HashSet<int>();
        ClassSource[] Subs(int parent,Func<int,bool>? filter=null)=>Groups.Subtypes
            .Where(s=>s.Parent==parent && (filter==null || filter(s.Id))).Select(s=>new ClassSource(s.Name,sub:s.Id)).ToArray();
        ClassSource[] Types(Func<int,bool> filter)=>Groups.Categories.Where(c=>filter(c.Id) && taken.Add(c.Id))
            .Select(c=>new ClassSource(c.Name,type:c.Id,children:Subs(c.Id))).ToArray();
        static bool Duty(int id)=>id is >=172 and <=178 or 180 or 208;
        return [
            new("装备","gear",children:[
                new("肝武本体（含盾）",RelicWeapons.Originals,children:Subs(-3)),
                new("肝武复制品（含哑光）",RelicWeapons.Replicas,children:Subs(-4)),
                new("副本装备","duty",children:Subs(-1,Duty)),
                new("制作与兑换装备","exchange",children:Subs(-1,i=>!Duty(i))),
                new("武器与盾","weapons",children:Types(Groups.Weapons.Contains)),
                new("防具","armor",children:Types(i=>i is >=34 and <=38)),
                new("饰品","accessories",children:Types(i=>i is >=40 and <=43)),
                new("生产采集工具","tools",children:Types(i=>i is >=12 and <=32 or 99))]),
            new("制作材料","materials",children:[
                new("特殊用途素材","special",children:Subs(-2)),
                ..Types(i=>i is 45 or >=48 and <=54 or 56)]),
            new("食品与药品","supplies",children:Types(i=>i is 44 or 46)),
            new("水产与钓饵","fishing",children:Types(i=>i is 33 or 47)),
            new("魔晶石与半魔晶石","materia",children:Types(i=>i is 58 or 83)),
            new("家具与房屋","housing",children:Types(i=>i is 57 or >=64 and <=80 or 95)),
            new("部队航行部件","voyage",children:Types(i=>i is >=90 and <=93 or >=101 and <=104)),
            new("宠物、幻卡与乐谱","collectibles",children:Types(i=>i is 81 or 86 or 94)),
            ..Types(_=>true)
        ];
    }
}

public sealed partial class Options
{
    internal const int MaxDepth=6;
    internal int ParentOf(int group)=>Classes.GetValueOrDefault(group)?.Parent??0;
    internal bool Within(int group,int ancestor)
    {
        for(int i=0;group!=0 && i<MaxDepth;i++,group=ParentOf(group))
            if(group==ancestor)return true;
        return false;
    }
    internal string GroupPath(int group)
    {
        string result=GroupName(group);
        for(int i=1;i<MaxDepth && (group=ParentOf(group))!=0;i++)result=GroupName(group)+" › "+result;
        return result;
    }
    internal bool Active(int id)
    {
        if(!Classes.TryGetValue(id,out var rule))return true;
        for(int depth=1;depth<=MaxDepth;depth++)
        {
            if(!rule.Enabled)return false;
            if(rule.Parent==0)return true;
            if(!Classes.TryGetValue(rule.Parent,out rule) || !rule.UseChildren)return false;
        }
        return false;
    }
    internal int Depth(int group)
    {
        int depth=0;
        while(group!=0 && depth<=MaxDepth)
        {
            if(!Classes.TryGetValue(group,out var r))return MaxDepth+1;
            depth++;group=r.Parent;
        }
        return depth;
    }
    private int PresetParent(int id)=>InitialGroups.HasTree(this)?InitialGroups.Nodes[id].Parent:0;
    internal bool ValidTree()=>Priority.All(id=>Depth(id)<=MaxDepth &&
        (!InitialGroups.Known(id) || ParentOf(id)==PresetParent(id)) && (ParentOf(id)!=0 || !Classes[id].FollowParent));
    internal bool CanMoveUnder(int id,int parent)
    {
        if(InitialGroups.Known(id) || !Classes.ContainsKey(id) || Within(parent,id))return false;
        int change=Depth(parent)+1-Depth(id);
        return change<=0 || Priority.All(child=>!Within(child,id) || Depth(child)+change<=MaxDepth);
    }
    internal bool MoveUnder(int id,int parent)
    {
        if(!CanMoveUnder(id,parent))return false;
        if(parent==0 && Classes[id].FollowParent)DetachRoute(id);
        Classes[id].Parent=parent;
        OrderTree();
        return true;
    }
    internal void MoveNear(int id,int near)
    {
        int at=Priority.IndexOf(near);
        if(id==near || at<0 || ParentOf(id)!=ParentOf(near) || !Priority.Remove(id))return;
        Priority.Insert(at,id);
        OrderTree();
    }
    // Postorder keeps each family contiguous for the planner. Top-level and
    // sibling order are the user's priorities. A parent only takes the remainder.
    private Dictionary<int,int[]>? childIndex;
    private int[]? customIndex;
    internal void OrderTree()
    {
        childIndex=null;
        customIndex=Priority.Where(i=>i>=1000).ToArray();
        if(!Priority.Any(i=>ParentOf(i)!=0))return;
        var children=Priority.ToLookup(ParentOf);
        childIndex=children.ToDictionary(c=>c.Key,c=>c.ToArray());
        var ordered=new List<int>(Priority.Count);
        void Visit(int parent)
        {
            foreach(var id in children[parent]){Visit(id);ordered.Add(id);}
        }
        Visit(0);
        Priority=ordered;
        customIndex=ordered.Where(i=>i>=1000).ToArray();
    }
    internal void NormalizeTree()
    {
        foreach(int id in Priority)
        {
            var r=Classes[id];
            if(InitialGroups.Known(id))r.Parent=PresetParent(id);
            else if(Depth(id)>MaxDepth || r.Parent!=0 && !Priority.Contains(r.Parent))r.Parent=0;
            if(r.Parent==0)r.FollowParent=false;
        }
        OrderTree();
    }
}
