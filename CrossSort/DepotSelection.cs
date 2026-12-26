namespace CrossSort;

// Cards may show the same group as a summary, primary and backup. Selection
// follows the group ID. Only the Shift anchor belongs to a specific card.
internal sealed class DepotSelection
{
    private readonly HashSet<int> ids=[];
    private (string Card,int Id) anchor;
    public IReadOnlySet<int> Ids=>ids;
    public int Count=>ids.Count;
    public bool Contains(int id)=>ids.Contains(id);
    public void Clear(){ids.Clear();anchor=default;}

    public void Single(string card,int id)
    {
        ids.Clear();ids.Add(id);anchor=(card,id);
    }

    public bool Press(string card,List<DepotRow> rows,int index,bool ctrl,bool shift)
    {
        int id=rows[index].Id;
        if(shift)
        {
            int start=card==anchor.Card?rows.FindIndex(row=>row.Id==anchor.Id):-1;
            if(!ctrl)ids.Clear();
            if(start<0){start=index;anchor=(card,id);}
            for(int i=Math.Min(index,start);i<=Math.Max(index,start);i++)ids.Add(rows[i].Id);
            return true;
        }
        anchor=(card,id);
        if(ctrl)
        {
            if(ids.Add(id))return true;
            ids.Remove(id);
            if(ids.Count==0)anchor=default;
            return false;
        }
        // An ordinary press on a selected row might begin a drag. Reduce the
        // selection only on release if the pointer did not start dragging.
        if(!ids.Contains(id))Single(card,id);
        return true;
    }

    public void Context(string card,int id)
    {
        if(!ids.Contains(id))Single(card,id);
    }

    internal DepotBatch Plan(Options rules,string? target,bool drag=false)
    {
        List<int> assign=[],follow=[];
        int inherited=0;
        foreach(int id in ids)
        {
            if(!rules.Classes.TryGetValue(id,out var rule))continue;
            if(target==null)
            {
                if(rule.Parent!=0 && !rule.FollowParent)follow.Add(id);
                continue;
            }

            // Stop at the first independent route. An unselected override in
            // the middle breaks inheritance from a selected grandparent.
            bool parentMoving=false;
            for(int p=rule.Parent;p!=0;p=rules.ParentOf(p))
            {
                if(ids.Contains(p)){parentMoving=true;break;}
                if(!rules.Classes[p].FollowParent)break;
            }
            if(rule.FollowParent && parentMoving){inherited++;continue;}
            if(rules.PrimaryOf(id)==target)continue;
            if(drag && !parentMoving && rule.Parent!=0 && !rule.FollowParent && !rules.HasOverflow(id) &&
                rules.PrimaryOf(rule.Parent)==target)follow.Add(id);
            else assign.Add(id);
        }
        return new(target,assign,follow,inherited);
    }
}

// Decide the complete operation from one snapshot, then refresh the preview
// and save once. In particular, changing a parent cannot affect later decisions.
internal sealed record DepotBatch(string? Target,List<int> Assign,List<int> Follow,int Inherited)
{
    internal int Changes=>Assign.Count+Follow.Count;
    internal void Apply(Options rules)
    {
        if(Target!=null)foreach(int id in Assign)rules.AssignDepot(id,Target);
        foreach(int id in Follow)rules.FollowRoute(id);
    }
}
