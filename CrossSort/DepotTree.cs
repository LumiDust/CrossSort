namespace CrossSort;

internal readonly record struct DepotRow(int Id,int Depth,bool Branch,bool Open,bool Summary);
internal enum DepotAction { None, Reorder, Follow, Assign }

// A card shows both its assigned branches and links to independently routed
// descendants. Folding is per card, independent of rule activation and priority.
internal sealed class DepotTree
{
    private readonly Options rules;
    private readonly ILookup<int,int> children;
    private readonly Dictionary<int,List<int>> exceptions=[];
    private readonly List<int> owners=[];

    internal DepotTree(Options rules)
    {
        this.rules=rules;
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

    internal bool Here(int id,string key)=>key=="auto"?rules.PrimaryOf(id)=="auto":rules.Assigned(id,key);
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
                foreach(int child in children[id])Show(child,depth+1);
            else if(exceptions.TryGetValue(id,out var list))
                foreach(int child in list)rows.Add(new(child,depth+1,false,false,true));
        }
        foreach(int id in owners)if(IsRoot(id,key))Show(id,0);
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
