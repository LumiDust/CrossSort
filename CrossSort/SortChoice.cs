namespace CrossSort;

// Shared by the main window and bell shortcut. Never serialize a one-run override.
internal sealed class SortChoice
{
    private bool? once;
    internal bool ReviewPending {get;private set;}
    internal bool Current(bool defaultQuick)=>once??defaultQuick;
    internal static string Name(bool quick)=>quick?"仅存背包余量":"全面整理";
    internal void Select(bool quick,bool defaultQuick)
    {
        once=quick==defaultQuick?null:quick;
        ReviewPending=false;
    }
    internal void RequestReview()=>ReviewPending=true;
    internal bool TakeReview()
    {
        bool pending=ReviewPending;
        ReviewPending=false;
        return pending;
    }
    internal void Reset(){once=null;ReviewPending=false;}
}
