namespace CrossSort;

// A signal schedules a complete read. Deltas can describe an unload, a split,
// or half a transfer, so they never update a cached stack directly.
internal sealed class ManualWatch
{
    public string? Key {get;private set;}
    public bool First {get;private set;}
    private Stack?[]? candidate;
    private long next,closeBy;
    private bool closing;

    public void Clear()
    {
        Key=null;candidate=null;next=closeBy=0;closing=false;First=true;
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

    public bool Observe(long now,Stack?[]? slots)
    {
        next=now+50;
        if(Key==null || slots?.Length!=(Key=="bird"?70:175))
        {candidate=null;return false;}
        bool same=candidate!=null && candidate.SequenceEqual(slots);
        // A suddenly empty container after closing can be a teardown. An
        // empty result must have been seen at least once with the UI open.
        if(closing && !same && slots.All(x=>x==null)){candidate=null;return false;}
        candidate=slots;
        if(!same)return false;
        next=now+(closing?90:350);
        return true;
    }

    public void Published()=>First=false;
}
