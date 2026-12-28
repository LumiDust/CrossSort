namespace CrossSort;

internal enum CapacityReason { Full, Strict, Excluded, NoBag, Transit, OriginalOnly }
internal sealed record CapacityRow(string Key,int Free,CapacityReason Reason);

// Captured before a failed allocation rolls back. Free slots belong to the
// partial plan, not to the current inventory or a promised final layout.
internal sealed record CapacityBlock(Stack Item,int Unplaced,List<CapacityRow> Rows,List<CapacityChange> Changes)
{
    internal int Slots=>1+(Unplaced-1)/Item.Limit;

    internal static CapacityBlock Describe(Stack item,int left,Options rules,Dictionary<string,Stack?[]> before,
        Dictionary<string,Stack?[]> output,bool transit,bool remoteOnly,int bagRoom)
    {
        var block=new CapacityBlock(item,left,[],[]);
        bool away=rules.NoBag.Contains(item.Id);
        foreach(var (key,slots) in output)
        {
            int free=slots.Count(x=>x==null);
            var reason=key=="bag" && transit?CapacityReason.Transit:
                key=="bag" && away?CapacityReason.NoBag:
                rules.Avoids(item.Group,key)?CapacityReason.Excluded:
                key=="bag" && (remoteOnly || bagRoom==0)?CapacityReason.OriginalOnly:
                key!="bag" && rules.Strict.Contains(key) && !rules.Assigned(item.Group,key)?CapacityReason.Strict:
                CapacityReason.Full;
            block.Rows.Add(new(key,reason==CapacityReason.Transit?before[key].Count(x=>x==null):free,reason));
            if(reason==CapacityReason.NoBag && before[key].Any(x=>x is {Locked:false} && x.Id==item.Id && x.Hq==item.Hq))
                block.Changes.Add(new(CapacityAction.AllowBag,key,item.Id));
            if(reason==CapacityReason.Excluded)
                block.Changes.Add(new(CapacityAction.AllowGroup,key,item.Id,rules.RouteOwner(item.Group)));
            if(reason==CapacityReason.Strict)
            {
                if(!away && rules.HomeFor(item.Id)!=key)
                    block.Changes.Add(new(CapacityAction.PreferItem,key,item.Id));
                block.Changes.Add(new(CapacityAction.OpenStore,key,item.Id));
            }
        }
        return block;
    }
}

internal enum CapacityAction { AllowBag, AllowGroup, PreferItem, OpenStore }
internal sealed record CapacityChange(CapacityAction Action,string Key,uint Id,int Group=0)
{
    internal Options Trial(Options current)
    {
        var copy=SortingPresets.Copy(current);
        Apply(copy);
        return copy;
    }

    internal void Apply(Options rules)
    {
        switch(Action)
        {
            case CapacityAction.AllowBag:
                var home=rules.HomeFor(Id);
                rules.SetNoBag(Id,false);
                rules.PreferItem(Id,home);
                break;
            case CapacityAction.AllowGroup:rules.AllowStore(Group,Key);break;
            case CapacityAction.PreferItem:rules.PreferItem(Id,Key);break;
            case CapacityAction.OpenStore:rules.Strict.Remove(Key);break;
        }
    }
}
