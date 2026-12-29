namespace CrossSort;

// A signal schedules a complete read. Deltas can describe an unload, a split,
// or half a transfer, so they never update a cached stack directly.
internal sealed class ManualWatch(RetainerReadings? readings)
{
    public ManualWatch():this(null){}
    public string? Key {get;private set;}
    public bool First {get;private set;}
    private readonly BellScan scan=new(readings);
    private long next,closeBy;
    private bool closing;

    public void Clear()
    {
        Key=null;scan.Clear();next=closeBy=0;closing=false;First=true;
    }

    public bool Due(string? visible,long now,bool changed)
    {
        if(visible!=null)
        {
            if(visible!=Key || closing){Clear();Key=visible;}
        }
        else
        {
            if(Key==null)return false;
            if(!closing){closing=true;closeBy=now+650;next=0;}
            if(now>=closeBy){Clear();return false;}
        }
        return changed || now>=next;
    }

    public bool Observe(long now,Stack?[]? slots,DisplayOrder? order=null)
    {
        next=now+50;
        if(Key==null)return false;
        if(closing && slots==null){scan.Clear();return false;}
        bool same=scan.Accept(Key,slots,order);
        // A suddenly empty container after closing can be a teardown. An
        // empty result must have been seen at least once with the UI open.
        if(closing && !same && slots!.All(x=>x==null)){scan.Clear();return false;}
        if(!same)return false;
        next=now+(closing?90:350);
        return true;
    }

    public void Published()=>First=false;

    // Never learn from the first snapshot, an unload, a swap, or a one-sided
    // update. Slot indices can change during sorting, so compare quantities.
    internal static (uint Id,bool Hq)? Deposited(Stack?[] oldBag,Stack?[] bag,Stack?[] oldStore,Stack?[] store)
    {
        if(oldBag.Length!=bag.Length || oldStore.Length!=store.Length)return null;
        static Dictionary<(uint Id,bool Hq),long> Delta(Stack?[] before,Stack?[] after)
        {
            Dictionary<(uint,bool),long> changes=[];
            void Add(Stack x,long count)
            {
                var key=(x.Id,x.Hq);
                long diff=changes.GetValueOrDefault(key)+count;
                if(diff==0)changes.Remove(key);else changes[key]=diff;
            }
            foreach(var x in before.OfType<Stack>())Add(x,-x.Count);
            foreach(var x in after.OfType<Stack>())Add(x,x.Count);
            return changes;
        }
        var added=Delta(oldStore,store);
        if(added.Count!=1)return null;
        var (key,qty)=added.First();
        if(qty<=0 || oldBag.Concat(store).Any(x=>x is {Locked:true} && x.Id==key.Id))return null;
        var removed=Delta(oldBag,bag);
        return removed.Count==1 && removed.GetValueOrDefault(key)==-qty?key:null;
    }
}
