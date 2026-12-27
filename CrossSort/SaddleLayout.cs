namespace CrossSort;

// The game shows 70 cells per tab. Each tab has two physical containers and
// its own sorter, with page indices starting at zero again for the extra tab.
internal static class SaddleLayout
{
    internal const int Page=35, Standard=2*Page, Expanded=2*Standard;
    internal static int Capacity(bool loaded,ulong stateOwner,ulong character,bool premium)=>
        !loaded || character==0 || stateOwner!=character?0:premium?Expanded:Standard;

    internal static bool Complete(string key,int length)=>key=="bird"?length is Standard or Expanded:length==175;
    internal static bool Matches(int observed,int expected)=>observed==expected && observed is Standard or Expanded;
    internal static bool PlanFits(IReadOnlyDictionary<string,Stack?[]> expected,int current)=>
        !expected.TryGetValue("bird",out var bird) || Matches(bird.Length,current);

    // Each sorter uses local coordinates. Translate its slots into the flat
    // container list only after the native reader has authorised every tab.
    internal static DisplayOrder? Order(ReadOnlySpan<int> lengths,ReadOnlySpan<SourceSlot> local)
    {
        if(!Complete("bird",local.Length) || lengths.Length*Page!=local.Length)return null;
        foreach(int length in lengths)if(length!=Page)return null;
        Span<SourceSlot> entries=stackalloc SourceSlot[local.Length];
        for(int i=0;i<local.Length;i++)
        {
            var src=local[i];
            if((uint)src.Page>1 || (uint)src.Slot>=Page)return null;
            entries[i]=new(src.Page+2*(i/Standard),src.Slot);
        }
        // Reject duplicate, missing and out-of-range coordinates across both tabs.
        return DisplayOrder.Create(lengths,entries);
    }
}
