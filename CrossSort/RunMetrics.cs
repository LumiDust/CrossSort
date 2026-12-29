namespace CrossSort;

// One instance per confirmed action, shared by preflight and replacement
// schedules. The local journal receives confirmed operations before the cursor advances.
internal sealed class RunMetrics
{
    internal readonly Guid TripRun=Guid.NewGuid();
    internal readonly Dictionary<(uint Id,bool Hq),int> TripBalance=[];
    internal Dictionary<(uint Id,bool Hq),Guid[]>? TripLists {get;set;}
    internal int Bells,Selections,Opens,Birds,Rereads,ResumedHere;
    internal Action<TransferRun,int>? OnVerified;
    private int notifiedThrough;
    internal static RunMetrics Tracking(Action<TransferRun,int> verified,RunMetrics? metrics=null)
    {
        metrics??=new();
        metrics.OnVerified=verified;
        return metrics;
    }
    // Confirmations are contiguous. Replacement plans retain both this run's
    // metrics and the prior step count, including late acknowledgements.
    internal void NotifyVerified(TransferRun job,int count)
    {
        if(count<=0 || job.TotalConfirmed<notifiedThrough)return;
        notifiedThrough=job.TotalConfirmed+count;
        OnVerified?.Invoke(job,count);
    }
    private readonly HashSet<string> visited=[];
    private int repeats;
    internal void OpenRetainer(string key)
    {
        Opens++;
        if(!visited.Add(key))repeats++;
    }
    internal long Started=Environment.TickCount64;
    private long? waitingSince;
    private long waited;

    internal void Handoff(long now,bool waiting)
    {
        if(waiting)waitingSince??=now;
        else if(waitingSince is {} start)
        {
            waited+=Math.Max(0,now-start);
            waitingSince=null;
        }
    }

    internal long WaitMs(long now)=>waited+(waitingSince is {} start?Math.Max(0,now-start):0);
    internal static StockAction ActionFor(TransferRun job)=>
        job.Notebook is {FromKit:true} or {FromAdvice:true} || job.RestockIds!=null ||
        job.Path.Target is {Refill:true,Returns:null}?StockAction.Pickup:StockAction.Move;
    internal static string Kind(TransferRun job)=>job.Path.Armory!=null?"兵装库":job.Path.GearIds!=null?"装备取件":job.Notebook?.FromAdvice==true?"库存补货":job.Notebook?.FromKit==true?"清单补货":
            job.RestockIds!=null?"备料":job.Path.Merge!=null?"合堆":job.Path.Target?.Label??
            (job.Path.Quick?"背包整理":job.Path.Transit!=null?"仅中转":"整理");
    internal RunSummary Snapshot(long now,bool completed,TransferRun job)
    {
        return new(Kind(job),completed,job.TotalConfirmed,Math.Max(0,now-Started),Bells,Selections,Opens,Birds,
            WaitMs(now),job.Refreshes,Rereads,ResumedHere,repeats);
    }
}

internal sealed record RunSummary(string Kind,bool Completed,int Confirmed,long Elapsed,int Bells,int Selections,
    int Opens,int Birds,long WaitMs,int Refreshes,int Rereads,int ResumedHere,int Repeats)
{
    internal string Title=>$"{Kind} · {(Completed?"完成":"停止")} · 已确认 {Confirmed} 步 · {Elapsed/1000.0:F1} 秒";
    internal string Detail=>$"开铃 {Bells} 次，选人 {Selections} 次，打开雇员栏 {Opens} 次（重复 {Repeats} 次），打开鸟包 {Birds} 次。"+
        $"名单等待 {WaitMs/1000.0:F1} 秒，库存变化复核 {Refreshes} 次，中断重读 {Rereads} 次，原地恢复 {ResumedHere} 次。";
}
