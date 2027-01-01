namespace CrossSort;

internal enum WindowTarget { Retainers, ReadBird, MoveBird, CheckBirdFirst, CloseStorageBird }
internal enum WindowAction { Wait, CloseBird, OpenBird, Ready }

// A transition issues at most one request and waits for the actual game windows.
// A loaded but hidden saddlebag can be an old cache. Never use it for verification.
internal sealed class InventoryGate(WindowTarget target,ulong owner,uint zone,long started)
{
    public readonly WindowTarget Target=target;
    public readonly ulong Owner=owner;
    public readonly uint Zone=zone;
    public bool Bell=>Target==WindowTarget.Retainers;
    public bool ClosingBird=>Bell || Target==WindowTarget.CloseStorageBird;
    public bool CanPrepare(long now)=>now-started<15000;
    public string Status=>Bell?"关闭鸟包，等待雇员铃就绪":ClosingBird?"关闭鸟包，复查背包空格":"打开陆行鸟鞍囊，核对全部可用格位";
    private bool requested;
    private readonly BellScan scan=new();

    public WindowAction Step(long now,bool bellOpen,bool visible,bool active,bool blocked,Stack?[]? slots)
    {
        if(now-started>=15000)throw new InvalidOperationException(Status+"超时。");
        if(bellOpen)throw new InvalidOperationException("切换仓库时雇员界面仍在使用中。");
        if(ClosingBird)
        {
            if(!active && !visible && !blocked)return WindowAction.Ready;
            if(!requested && visible && active){requested=true;return WindowAction.CloseBird;}
            return WindowAction.Wait;
        }
        if(!blocked && active && visible && scan.Accept("bird",slots))return WindowAction.Ready;
        if(blocked || !visible || !active)scan.Clear();
        if(!requested && !blocked && !visible && !active){requested=true;return WindowAction.OpenBird;}
        return WindowAction.Wait;
    }
}
