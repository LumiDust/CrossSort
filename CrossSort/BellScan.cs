namespace CrossSort;

// Never retain a pointer or a game inventory struct across frames.
internal sealed class BellScan
{
    private string? owner;
    private Stack?[]? pending;

    public bool Accept(string key, Stack?[]? slots)
    {
        if(string.IsNullOrEmpty(key) || slots==null || !SaddleLayout.Complete(key,slots.Length)) { Clear(); return false; }
        bool ready=owner==key && pending!=null && pending.SequenceEqual(slots);
        owner=key; pending=slots;
        return ready;
    }

    public void Clear() { owner=null; pending=null; }
}
