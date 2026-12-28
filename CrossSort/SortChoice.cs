namespace CrossSort;

// Shared by the main window and bell shortcut. Never serialize a one-run override.
internal sealed class SortChoice
{
    private bool? once;
    private QuickGoal? target;
    private bool selected;
    internal QuickGoal? Goal(Options options)=>options.TransitOnly?null:
        selected?target:options.Trip is {Space:>0} profile?new(profile.Space):options.FreeByDefault?new(options.FreeSlotTarget):null;
    internal void SelectGoal(QuickGoal goal)
    {
        selected=true;target=goal;once=true;ReviewPending=false;
    }
    internal bool ReviewPending {get;private set;}
    internal bool Current(bool defaultQuick)=>once??defaultQuick;
    internal static string Name(bool quick)=>quick?"背包整理":"全面整理";
    internal void Select(bool quick,bool defaultQuick)
    {
        selected=true;target=null;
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
    internal void Reset(){once=null;ReviewPending=false;selected=false;target=null;}
}
