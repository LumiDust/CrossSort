namespace CrossSort;

// Never retain a pointer or a game inventory struct across frames.
internal sealed class BellScan(RetainerReadings? readings)
{
    public BellScan():this(null){}
    private string? owner;
    private Stack?[]? pending;
    private DisplayOrder? mapping;

    public bool Accept(string key,Stack?[]? slots,DisplayOrder? order=null)
    {
        bool retainer=readings!=null && key!="bird" && !string.IsNullOrEmpty(key);
        if(retainer)readings!.Invalidate(key);
        if(string.IsNullOrEmpty(key) || slots==null || !SaddleLayout.Complete(key,slots.Length) ||
           retainer && order==null){Clear();return false;}
        bool ready=owner==key && pending!=null && pending.SequenceEqual(slots) &&
            (mapping==null?order==null:mapping.SameAs(order));
        owner=key;pending=slots;mapping=order;
        if(ready && retainer)readings!.Verify(key,slots,order!);
        return ready;
    }

    public void Clear() { owner=null; pending=null; mapping=null; }
}
