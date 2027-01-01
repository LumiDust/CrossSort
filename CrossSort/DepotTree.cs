namespace CrossSort;

public sealed partial class Options
{
    // Placement order belongs to a store. Matching precedence stays in Priority.
    public Dictionary<string,List<int>> StorePriorities {get;set;}=[];
    internal IEnumerable<int> LocalRows(string key,IEnumerable<int> ids)
    {
        if(StorePriorities?.GetValueOrDefault(key) is not {Count:>0} order)return ids;
        return ids.OrderBy(id=>{int at=order.IndexOf(id);return at>=0?at:int.MaxValue;});
    }
    internal int PlacementRank(string key,int id)
    {
        int global=Priority.IndexOf(id);
        if(global<0)return int.MaxValue;
        if(StorePriorities?.GetValueOrDefault(key) is not {Count:>0} order)return global;
        int root=-1,child=-1;
        for(int p=id,depth=0;p!=0 && depth<MaxDepth;p=ParentOf(p),depth++)
        {
            int at=order.IndexOf(p);
            if(at>=0){if(child<0)child=at;root=at;}
            if(ParentOf(p)==0 || !Assigned(ParentOf(p),key))break;
        }
        int size=Priority.Count+1;
        return root<0?size*size+global:root*size+(child==root?size-1:child);
    }
    internal static List<int>? InsertRows(IEnumerable<int> rows,IReadOnlySet<int> selected,int near,bool after)
    {
        var list=rows.Distinct().ToList();
        var move=list.Where(selected.Contains).ToList();
        if(move.Count==0 || move.Count!=selected.Count || selected.Contains(near) || !list.Contains(near))return null;
        var next=list.Where(id=>!selected.Contains(id)).ToList();
        next.InsertRange(next.IndexOf(near)+(after?1:0),move);
        return list.SequenceEqual(next)?null:next;
    }
    internal void SetLocalRows(string key,List<int> order)
    {
        StorePriorities??=[];
        var previous=StorePriorities.GetValueOrDefault(key)??[];
        StorePriorities[key]=order.Concat(previous).Where(Classes.ContainsKey).Distinct().ToList();
    }
}

internal readonly record struct DepotRow(int Id,int Depth,bool Branch,bool Open,bool Summary);
internal enum DepotAction { None, Reorder, Follow, Assign }

// A card shows both its assigned branches and links to independently routed
// descendants. Folding is per card, independent of rule activation and priority.
internal sealed class DepotTree
{
    private readonly Options rules;
    private readonly IReadOnlyDictionary<int,string>? plannedHomes;
    private readonly ILookup<int,int> children;
    private readonly Dictionary<int,List<int>> exceptions=[];
    private readonly List<int> owners=[];

    internal DepotTree(Options rules,IReadOnlyDictionary<int,string>? plannedHomes=null)
    {
        this.rules=rules;
        this.plannedHomes=plannedHomes;
        children=rules.Priority.ToLookup(rules.ParentOf);
        foreach(int id in rules.Priority)
        {
            if(rules.RouteOwner(id)!=id)continue;
            owners.Add(id);
            for(int p=rules.ParentOf(id);p!=0;p=rules.ParentOf(p))
            {
                if(!exceptions.TryGetValue(p,out var list))exceptions[p]=list=[];
                list.Add(id);
            }
        }
    }

    internal bool Here(int id,string key)
    {
        if(plannedHomes!=null && rules.Recommended(id) && plannedHomes.TryGetValue(rules.RouteOwner(id),out var actual))
            return key==actual;
        return key=="auto"?rules.PrimaryOf(id)=="auto":rules.Assigned(id,key);
    }
    private bool IsRoot(int id,string key)
    {
        if(!Here(id,key))return false;
        // The same child may have an independent route back to this card
        // (including a backup). Only show it once, under its ancestor.
        for(int p=rules.ParentOf(id);p!=0;p=rules.ParentOf(p))
            if(Here(p,key))return false;
        return true;
    }

    internal List<DepotRow> Rows(string key,IReadOnlySet<(string Key,int Group)> expanded)
    {
        var rows=new List<DepotRow>();
        void Show(int id,int depth)
        {
            bool branch=children.Contains(id);
            bool open=branch && expanded.Contains((key,id));
            rows.Add(new(id,depth,branch,open,false));
            if(open)
                foreach(int child in rules.LocalRows(key,children[id]))Show(child,depth+1);
            else if(exceptions.TryGetValue(id,out var list))
                foreach(int child in list)rows.Add(new(child,depth+1,false,false,true));
        }
        foreach(int id in rules.LocalRows(key,owners.Where(id=>IsRoot(id,key))))Show(id,0);
        return rows;
    }

    // A parent summarizes the space reserved by its own routing policy.
    // Children with another destination have their own counters.
    internal Dictionary<int,int> Counts(Stack?[]? slots,Func<Stack,int>? placed=null)
    {
        Dictionary<int,int> counts=[];
        if(slots==null)return counts;
        foreach(var item in slots)
        {
            if(item==null)continue;
            int group=placed?.Invoke(item)??item.Group;
            int owner=rules.RouteOwner(group);
            for(int id=group;id!=0;id=rules.ParentOf(id))
            {
                counts[id]=counts.GetValueOrDefault(id)+1;
                if(id==owner)break;
            }
        }
        return counts;
    }

    internal DepotAction ActionFor(int id,string source,string target,int near)
    {
        if(!rules.Classes.TryGetValue(id,out var rule))return DepotAction.None;
        if(source==target && near!=0 && near!=id && rules.ParentOf(near)==rule.Parent)
            return DepotAction.Reorder;
        if(rule.Parent!=0 && !rule.FollowParent && !rules.HasOverflow(id) &&
            target==rules.PrimaryOf(rule.Parent) && (source!=target || near!=0 && rules.Within(rule.Parent,near)))
            return DepotAction.Follow;
        if(source==target || rules.PrimaryOf(id)==target)return DepotAction.None;
        return DepotAction.Assign;
    }

    internal bool Drop(int id,string source,string target,int near)
    {
        switch(ActionFor(id,source,target,near))
        {
            case DepotAction.Reorder:rules.MoveNear(id,near);break;
            case DepotAction.Follow:rules.FollowRoute(id);break;
            case DepotAction.Assign:rules.AssignDepot(id,target);break;
            default:return false;
        }
        return true;
    }
}
