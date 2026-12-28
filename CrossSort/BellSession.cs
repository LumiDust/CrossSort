namespace CrossSort;

internal record struct BellCandidate(int Index, float Distance, bool Targetable, bool InRange, bool NativeRange=false);
internal enum BellPhase { Idle, Searching, Opening, Engaged, Stopped }

// One explicit request may dispatch at most one interaction. Never keep a game pointer here.
internal sealed class BellSession
{
    public BellPhase Phase { get; private set; }
    public string Message { get; private set; } = "";
    public int ApproachIndex {get;private set;}=-1;
    public void Walking(string text){if(Searching)Message=text;}
    public void AllowApproach(long now){if(Searching)deadline=now+120000;}
    public bool Searching => Phase==BellPhase.Searching;
    public bool Pending => Phase is BellPhase.Searching or BellPhase.Opening;
    public bool CoolingDown(long now)=>now<cooldown;
    private long deadline, cooldown, resumeAt;
    private uint zone;
    private ulong owner;

    public static bool IsBellName(string name,string localized)
    {
        var text=name.Trim();
        return text.Length>0 && (text.Equals(localized,StringComparison.OrdinalIgnoreCase) ||
            text is "雇员铃" or "雇员传唤铃" or "传唤铃" or "雇員鈴" or "リテイナーベル" ||
            text.Equals("Summoning Bell",StringComparison.OrdinalIgnoreCase));
    }

    public void Start(long now,ulong player,uint territory)
    {
        if(Pending) return;
        if(now<cooldown) {Stop("刚刚已请求开铃，请稍后再试。");return;}
        if(player==0 || territory==0) {Stop("请先登录角色并等待场景加载。");return;}
        owner=player; zone=territory;
        Phase=BellPhase.Searching;
        Message="正在查找附近的雇员铃…";
        deadline=now+45000;
    }

    public void Stop(string reason="")
    {
        resumeAt=0;ApproachIndex=-1;
        Phase=reason.Length==0 ? BellPhase.Idle : BellPhase.Stopped;
        Message=reason;
    }

    public int Step(long now,ulong player,uint territory,bool engaged,string blocked,IEnumerable<BellCandidate> candidates,
        Func<int,bool>? settled=null)
    {
        ApproachIndex=-1;
        if(Pending && (owner!=player || zone!=territory))
        {
            Stop("角色或地图已切换，已停止找铃。");return -1;
        }
        if(engaged)
        {
            Phase=BellPhase.Engaged; Message="";return -1;
        }
        if(Phase==BellPhase.Engaged) Stop();
        if(Phase==BellPhase.Stopped)
        {
            if(resumeAt==0) resumeAt=now+5000;
            if(now<resumeAt) return -1;
            Stop();
        }
        if(Pending && now>=deadline)
        {
            Stop(Searching?"寻找可交互的雇员铃超时，已停止。":"雇员列表未打开，请靠近雇员铃并确认没有遮挡后重试。");
            return -1;
        }
        if(Phase==BellPhase.Opening) return -1;
        if(blocked.Length>0)
        {
            if(Searching) Stop(blocked+"，自动找铃已停止。");
            else Message=blocked;
            return -1;
        }
        BellCandidate? nearest=null, usable=null, approach=null;
        foreach(var b in candidates)
        {
            if(!float.IsFinite(b.Distance) || b.Distance<0) continue;
            if(nearest==null || b.Distance<nearest.Value.Distance) nearest=b;
            if(b.Targetable && (approach==null || b.Distance<approach.Value.Distance))approach=b;
            if(b.Targetable && b.InRange && (usable==null || b.Distance<usable.Value.Distance)) usable=b;
        }
        if(usable is {} hit)
        {
            if(!Searching) {Message=$"最近可用的雇员铃距你 {hit.Distance:F1} 米";return -1;}
            if(settled!=null && !settled(hit.Index))
            {
                if(Searching)Message=$"已靠近雇员铃 {hit.Distance:F1} 米，等待站稳…";return -1;
            }
            Phase=BellPhase.Opening;
            deadline=cooldown=now+5000;
            Message=$"正在与 {hit.Distance:F1} 米外的雇员铃交互，等待列表…";
            return hit.Index;
        }
        if(Searching && approach is {} next)ApproachIndex=next.Index;
        Message=nearest is not {} near ? "附近未发现雇员铃，请走到雇员铃附近" :
            near.Targetable ? $"最近的雇员铃距你 {near.Distance:F1} 米，请再靠近一些" :
            $"最近的雇员铃距你 {near.Distance:F1} 米，暂时不可交互";
        if(Searching) Message+=$"  ·  走近后自动打开（{(deadline-now+999)/1000} 秒）";
        return -1;
    }
}
