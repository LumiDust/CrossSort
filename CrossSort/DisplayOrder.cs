namespace CrossSort;

// Sorter entries describe which physical container slot occupies each visible cell.
// Pages in memory (e.g. 7 x 25 for retainers) are independent of the 35-cell UI pages.
internal readonly record struct SourceSlot(int Page, int Slot);
internal sealed class DisplayOrder
{
    private readonly int[] sourceAt;
    private readonly int[] displayAt;
    private readonly SourceSlot[] coordinates;
    public SourceSlot PhysicalAt(int displayed)=>coordinates[displayed];
    internal bool SameAs(DisplayOrder? other)=>other!=null && coordinates.AsSpan().SequenceEqual(other.coordinates);
    public int Reordered=>sourceAt.Where((slot,index)=>slot!=index).Count();
    private DisplayOrder(int[] source,int[] display,SourceSlot[] slots) {sourceAt=source;displayAt=display;coordinates=slots;}
    public int DisplayAt(int physical)=>(uint)physical<displayAt.Length?displayAt[physical]:-1;
    public int DisplayAt(SourceSlot physical)=>Array.IndexOf(coordinates,physical);
    public T[] Apply<T>(T[] physical)
    {
        if(physical.Length!=sourceAt.Length) throw new ArgumentException("Inventory size changed");
        var cells=new T[physical.Length];
        for(int i=0;i<cells.Length;i++) cells[i]=physical[sourceAt[i]];
        return cells;
    }
    public static DisplayOrder? Create(ReadOnlySpan<int> lengths,ReadOnlySpan<SourceSlot> entries)
    {
        if(lengths.IsEmpty || entries.IsEmpty) return null;
        Span<int> starts=stackalloc int[lengths.Length];
        int n=0;
        for(int i=0;i<lengths.Length;i++)
        {
            if(lengths[i]<=0 || lengths[i]>entries.Length-n) return null;
            starts[i]=n;
            n+=lengths[i];
        }
        if(n!=entries.Length) return null;
        int[] source=new int[n],display=new int[n];
        Array.Fill(display,-1);
        for(int i=0;i<n;i++)
        {
            var (p,s)=entries[i];
            if((uint)p>=lengths.Length || (uint)s>=lengths[p]) return null;
            int index=starts[p]+s;
            if(display[index]>=0) return null;
            display[index]=i;source[i]=index;
        }
        return new(source,display,entries.ToArray());
    }
}
