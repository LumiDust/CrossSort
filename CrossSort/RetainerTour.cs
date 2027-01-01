namespace CrossSort;

internal enum BellHandoff { Wait, Ready, Reopen, Stop }
internal enum TourPhase { List, Greeting, Inventory, Leaving, Returning, Closing, Complete, Stopped }
internal enum TourAction { None, Choose, Talk, OpenInventory, CloseInventory, Quit, CloseList, Commit }
internal record RetainerRow(string Key,string Name,int Index);
internal readonly record struct TourFrame(bool List=false, bool Bell=true, string? Active=null,
    bool Menu=false, bool Talk=false, bool Inventory=false, bool Stable=false, bool Confirmation=false);

// Only transient flags and verified IDs enter this state machine. Every transition waits for UI feedback.
internal sealed class RetainerTour(long now,ulong character,uint territory,HashSet<string> excluded,HashSet<string>? selected=null,List<string>? visits=null,string? finishAt=null)
{
    public readonly ulong Character=character;
    public uint Territory {get;private set;}=territory;
    public TourPhase Phase { get; private set; }=TourPhase.List;
    public List<RetainerRow> Queue { get; private set; }=[];
    public int ReadCount { get; private set; }
    public RetainerRow? Current { get; private set; }
    public string Failure { get; private set; }="";
    public bool Running=>Phase is not (TourPhase.Stopped or TourPhase.Complete);
    private long deadline=now+51000;
    private long next;
    private int talks;
    private bool initialized;
    private bool waiting,seenBell,canReopen,external;
    private long? quiet,closed;
    public bool WaitingForList=>waiting && seenBell;
    internal bool BeforeFirstBell=>Phase==TourPhase.List && waiting && !seenBell && Queue.Count==0;
    internal void AllowApproach(long time,uint zone)
    {
        if(!BeforeFirstBell)throw new InvalidOperationException("雇员名单状态已变化，已停止找铃。");
        Territory=zone;deadline=time+126000;
    }
    public void WaitForInitialList(bool openedByUs)
    {
        waiting=true;canReopen=openedByUs;
    }

    // Never select, dismiss, or answer another plugin's UI. Only a continuous
    // ready list can transfer control. The absolute timeout survives each cycle.
    public BellHandoff Handoff(long time,bool engaged,bool listReady,bool busy,bool mayReopen,bool venture=false)
    {
        if(!waiting)return BellHandoff.Ready;
        if(engaged && !seenBell){seenBell=true;deadline=time+120000;}
        if(time>=deadline)
        {
            Stop("等待雇员名单稳定超时，未接管其他操作。");
            return BellHandoff.Stop;
        }
        if(engaged)closed=null;
        if(!engaged || !listReady || busy || venture)
        {
            quiet=null;
            if(engaged && venture)external=true;
            if(!engaged && external && canReopen && !busy && mayReopen)
            {
                closed??=time;
                if(time-closed>=2000){canReopen=false;return BellHandoff.Reopen;}
            }
            else closed=null;
            return BellHandoff.Wait;
        }
        quiet??=time;
        if(time-quiet<(external?2200:1400))return BellHandoff.Wait;
        waiting=false;deadline=time+15000;
        return BellHandoff.Ready;
    }

    public void HoldInventory(long time)
    {
        if(Phase==TourPhase.Inventory) deadline=time+15000;
    }

    // The sale path waits for a receipt and for its own window to close.
    // A second source menu for the same retainer needs no return to the list.
    public bool CompleteSaleVisit(long time)
    {
        if(Phase!=TourPhase.Inventory || Current==null || ReadCount>=Queue.Count ||
           Current.Key!=Queue[ReadCount].Key)return false;
        ReadCount++;
        bool reuse=ReadCount<Queue.Count && Queue[ReadCount].Key==Current.Key;
        Enter(time,reuse?TourPhase.Greeting:TourPhase.Leaving,TourAction.None);
        return true;
    }

    // Intercept only the final read's CloseInventory, before Hide is sent.
    // Rebind the remaining visits to verified roster rows without selecting again.
    public bool ContinueInPlace(long time,IReadOnlyList<string> route)
    {
        if(finishAt==null || Phase!=TourPhase.Leaving || ReadCount!=Queue.Count ||
           Current?.Key!=finishAt || route.Count==0 || route[0]!=finishAt)return false;
        var rows=Queue.ToDictionary(x=>x.Key);
        if(!route.All(rows.ContainsKey))return false;
        Queue=route.Select(id=>rows[id]).ToList();
        ReadCount=0;
        Enter(time,TourPhase.Inventory,TourAction.None);
        return true;
    }

    // A changed preview can still begin its new route at this open inventory.
    public bool Rebind(long time,IReadOnlyList<string> route,IReadOnlyDictionary<string,string> roster)
    {
        if(Phase!=TourPhase.Inventory || Current==null || route.Count==0 || route[0]!=Current.Key ||
           !route.All(roster.ContainsKey) || roster[Current.Key]!=Current.Name)return false;
        Queue=route.Select(id=>new RetainerRow(id,roster[id],-1)).ToList();
        ReadCount=0;
        HoldInventory(time);
        return true;
    }

    // A new read may start at the previous run's still-open inventory. Leave
    // that verified retainer first, without counting it as a fresh snapshot.
    public bool BeginReturn(long time,RetainerRow active)
    {
        if(Phase!=TourPhase.List || initialized || visits!=null || string.IsNullOrWhiteSpace(active.Key))return false;
        Current=active;
        Enter(time,TourPhase.Leaving,TourAction.CloseInventory);
        return true;
    }
    public string Status=>Phase switch
    {
        TourPhase.List=>WaitingForList?"等待雇员轮询结束、名单和库存稳定":"等待雇员名单",
        TourPhase.Greeting=>"等待雇员菜单",
        TourPhase.Inventory=>"打开道具管理，核对 175 格库存",
        TourPhase.Leaving=>"关闭物品栏，等待雇员菜单",
        TourPhase.Returning=>"让雇员返回，等待名单",
        TourPhase.Closing=>"关闭雇员名单",
        TourPhase.Complete=>"读取完成",
        _=>Failure
    };

    public TourAction Stop(string why)
    {
        Failure=why;Phase=TourPhase.Stopped;
        return TourAction.None;
    }

    private TourAction Enter(long time,TourPhase phase,TourAction action)
    {
        Phase=phase;
        next=time+400;
        deadline=time+15000;
        talks=0;
        return action;
    }

    public TourAction Step(long time,TourFrame f,IReadOnlyList<RetainerRow>? list=null)
    {
        if(!Running) return TourAction.None;
        if(f.Confirmation) return Stop("出现确认窗口，已停止。请自行处理。");
        if(time>=deadline) return Stop(Status+"超时，请检查当前窗口。");
        if(time<next) return TourAction.None;
        if(Phase==TourPhase.Closing)
            return !f.List && !f.Bell ? Enter(time,TourPhase.Complete,TourAction.Commit) : TourAction.None;
        if(Phase==TourPhase.List && f.Bell && !f.List && (f.Inventory||f.Menu||f.Talk))
            return Stop("请先返回雇员名单再开始读取。");
        if((Phase==TourPhase.List || Phase==TourPhase.Returning) && f.List)
        {
            if(!f.Bell || list==null || f.Menu || f.Inventory || f.Talk) return TourAction.None;
            if(!RetainerRoster.Valid(list))return Stop("雇员名单重复或不完整，已停止。请重新核对名单。");
            if(!initialized)
            {
                var available=list.Where(x=>!excluded.Contains(x.Key) && (selected==null || selected.Contains(x.Key))).ToList();
                if(selected!=null && !selected.SetEquals(available.Select(x=>x.Key)))
                    return Stop("所选雇员未全部出现在名单中，请重新核对范围。");
                if(visits!=null && (visits.Count==0 || visits.Any(id=>!available.Any(r=>r.Key==id))))
                    return Stop("无法确认转存目标，请重读名单。");
                Queue=visits==null?available:visits.Select(id=>available.Single(r=>r.Key==id)).ToList();
                if(visits==null && finishAt!=null)Queue=Queue.OrderBy(row=>row.Key==finishAt).ToList();
                initialized=true;
            }
            else if(Queue.Any(planned=>!list.Any(r=>r.Key==planned.Key && r.Name==planned.Name)) ||
                selected==null && visits==null && list.Count(r=>!excluded.Contains(r.Key))!=Queue.Count)
                return Stop("雇员名单或可用状态已变化，请重新读取。");
            if(ReadCount==Queue.Count)
                return Enter(time,TourPhase.Closing,TourAction.CloseList);
            Current=list.SingleOrDefault(x=>x.Key==Queue[ReadCount].Key);
            if(Current==null || Current.Name!=Queue[ReadCount].Name) return Stop("所选雇员名单已变化，请重新选择范围。");
            return Enter(time,TourPhase.Greeting,TourAction.Choose);
        }
        if(Phase==TourPhase.List) return TourAction.None;
        if(!f.Bell || f.List) return TourAction.None;
        if(f.Active!=null && f.Active!=Current?.Key && (f.Menu||f.Inventory||f.Talk))
            return Stop("当前雇员与计划不符，已停止读取。");
        if(f.Talk && !f.Menu && !f.Inventory && Phase is TourPhase.Greeting or TourPhase.Returning &&
           (f.Active==Current?.Key || Phase==TourPhase.Returning && f.Active==null))
        {
            if(++talks>4) return Stop("雇员对话未结束，请检查游戏窗口。");
            next=time+750;
            return TourAction.Talk;
        }
        if(f.Active!=Current?.Key) return TourAction.None;
        if(Phase==TourPhase.Greeting && f.Menu && !f.Inventory && !f.Talk)
            return Enter(time,TourPhase.Inventory,TourAction.OpenInventory);
        if(Phase==TourPhase.Inventory && f.Inventory && f.Stable && !f.Talk)
        {
            ReadCount++;
            return Enter(time,TourPhase.Leaving,TourAction.CloseInventory);
        }
        if(Phase==TourPhase.Leaving && !f.Inventory && f.Menu && !f.Talk)
            return Enter(time,TourPhase.Returning,TourAction.Quit);
        return TourAction.None;
    }

    // The item entry contains a dynamic occupancy suffix, e.g. 道具管理 [现使用栏位：139/175].
    public static int MenuIndex(IEnumerable<string> entries,string label)
    {
        static string Title(string value)
        {
            int cut=value.IndexOfAny(['[','［']);
            return (cut<0?value:value[..cut]).Trim().TrimEnd('.','。');
        }
        string expected=Title(label);
        if(expected.Length==0) return -1;
        int match=-1, i=0;
        foreach(string item in entries)
        {
            if(Title(item)==expected)
            {
                if(match>=0) return -1;
                match=i;
            }
            i++;
        }
        return match;
    }
}
