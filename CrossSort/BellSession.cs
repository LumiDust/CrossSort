using System.Numerics;

namespace CrossSort;

internal record struct BellCandidate(int Index,float Distance,bool Targetable,bool InRange,bool NativeRange=false,ulong Id=0,
    Vector3 PlayerPosition=default);
internal enum BellPhase { Idle, Searching, Opening, Engaged, Stopped }

// A first-visit inventory tour may recheck an unanswered bell once. Never hold an object pointer.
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
    private ulong dispatched;
    private Vector3 attemptedFrom;
    private bool triedStep;
    private long sentAt;
    internal bool PositionRejected {get;private set;}
    public ulong RetryTarget {get;private set;}
    internal bool AwaitingReply=>Phase==BellPhase.Opening || Searching && RetryTarget!=0;
    internal readonly BellFocus Focus=new();
    internal bool CanFollow(long now,ulong player,uint territory)=>
        Searching && owner==player && territory==zone && now<deadline;
    internal bool CanPrepare(long now,ulong player,uint territory)=>
        RetryTarget==0 && CanFollow(now,player,territory);

    // The CN client can report LogMessage 1308 through both toast and chat.
    // Only record the rejection here. The framework must still observe the UI first.
    internal bool PositionError(long now,string text)
    {
        if(Phase!=BellPhase.Opening || dispatched==0 || PositionRejected || now<sentAt || now-sentAt>3000 ||
           text.Trim().TrimEnd('。','!','！') is not ("当前位置无法进行该操作" or "当前位置无法操作"))return false;
        PositionRejected=true;
        deadline=Math.Min(deadline,now+800);
        return true;
    }

    internal bool ChangedPosition(Vector3 position)
    {
        var delta=position-attemptedFrom;
        float distance2=delta.X*delta.X+delta.Z*delta.Z;
        return float.IsFinite(distance2) && distance2>=0.25f*0.25f && MathF.Abs(delta.Y)<0.6f;
    }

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
        dispatched=RetryTarget=0;Focus.Reset();triedStep=PositionRejected=false;
        Phase=BellPhase.Searching;
        Message="正在查找附近的雇员铃…";
        deadline=now+45000;
    }

    public void Stop(string reason="")
    {
        resumeAt=0;ApproachIndex=-1;dispatched=RetryTarget=0;Focus.Reset();
        Phase=reason.Length==0 ? BellPhase.Idle : BellPhase.Stopped;
        Message=reason;
    }

    public int Step(long now,ulong player,uint territory,bool engaged,string blocked,IEnumerable<BellCandidate> candidates,
        Func<int,bool>? settled=null,bool recover=false,bool occupiedOnly=false,Action<int>? stepAside=null)
    {
        ApproachIndex=-1;
        if(Pending && (owner!=player || zone!=territory))
        {
            Stop("角色或地图已切换，已停止找铃。");return -1;
        }
        if(engaged)
        {
            if(AwaitingReply && occupiedOnly)
            {
                // A transient flag can also arrive while checking a new position.
                // Keep the current phase until a real list or menu takes over.
                if(now>=deadline+5000)Stop("游戏仍在交互中，雇员名单未出现。请先退出交互再重试。");
                else Message="雇员铃已响应，等待雇员名单…";
                return -1;
            }
            dispatched=RetryTarget=0;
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
            if(Phase==BellPhase.Opening && recover && dispatched!=0 && RetryTarget==0 && blocked=="")
            {
                RetryTarget=dispatched;deadline=now+8000;Phase=BellPhase.Searching;
                Message=(PositionRejected?"当前位置无法开铃":"未见雇员名单")+"，正在核对站位…";
                return -1;
            }
            Stop(RetryTarget!=0 && Searching?"未能确认新的开铃位置，请向旁边走一步后重试。":
                PositionRejected?"当前位置无法开铃，请向旁边走一步后重试。":
                RetryTarget!=0?"换位后仍未见雇员名单，已停止重试。":
                Searching?"寻找可交互的雇员铃超时，已停止。":"雇员列表未打开，请靠近雇员铃并确认没有遮挡后重试。");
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
            if(RetryTarget!=0 && (b.Id!=RetryTarget || !b.NativeRange || !b.InRange))continue;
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
            if(RetryTarget!=0 && !ChangedPosition(hit.PlayerPosition))
            {
                if(!triedStep && stepAside!=null)
                {
                    triedStep=true;
                    stepAside(hit.Index);
                }
                if(Searching)Message="请向旁边走一步，站稳后自动重试开铃。";
                return -1;
            }
            Phase=BellPhase.Opening;
            dispatched=hit.Id;
            sentAt=now;attemptedFrom=hit.PlayerPosition;PositionRejected=false;
            deadline=cooldown=now+5000;
            Message=$"正在与 {hit.Distance:F1} 米外的雇员铃交互，等待列表…";
            return hit.Index;
        }
        if(RetryTarget!=0){Stop("原雇员铃已不在交互范围内，未重新寻路或传送。");return -1;}
        if(Searching && approach is {} next)ApproachIndex=next.Index;
        Message=nearest is not {} near ? "附近未发现雇员铃，请走到雇员铃附近" :
            near.Targetable ? $"最近的雇员铃距你 {near.Distance:F1} 米，请再靠近一些" :
            $"最近的雇员铃距你 {near.Distance:F1} 米，暂时不可交互";
        if(Searching) Message+=$"  ·  走近后自动打开（{(deadline-now+999)/1000} 秒）";
        return -1;
    }
}

internal enum FocusStep { Select, Wait, Ready, Stop }
internal sealed class BellFocus
{
    private ulong expected;
    private long selectedAt;
    internal void Reset()=>expected=0;
    internal FocusStep Check(long now,ulong id,bool selected,bool retry,bool otherTarget)
    {
        if(id==0 || expected!=0 && expected!=id || retry && otherTarget)return FocusStep.Stop;
        if(expected==0)
        {
            expected=id;selectedAt=now;
            return selected?FocusStep.Ready:FocusStep.Select;
        }
        if(selected)return FocusStep.Ready;
        return now-selectedAt<800?FocusStep.Wait:FocusStep.Stop;
    }
}

internal enum MountPhase { Off, Ground, Air, Passenger, Transition }
internal enum MountStep { Ready, Land, Manual, Wait, Dismount }

// A request owns at most one dismount, never a forced landing or a second toggle.
internal sealed class BellMount
{
    internal const uint ActionId=23;
    private MountPhase last;
    private long? idleAt,sent;
    internal bool Pending {get;private set;}
    internal void Reset(){Pending=false;idleAt=sent=null;last=MountPhase.Off;}
    internal MountStep Step(long now,MountPhase mode,bool idle)
    {
        if(mode==MountPhase.Off && !Pending)return MountStep.Ready;
        Pending=true;
        if(!idle || mode!=last)idleAt=null;
        last=mode;
        if(mode==MountPhase.Air)return MountStep.Land;
        if(mode==MountPhase.Passenger)return MountStep.Manual;
        if(mode==MountPhase.Transition)return MountStep.Wait;
        if(mode==MountPhase.Ground && sent is {} at)return now-at<4000?MountStep.Wait:MountStep.Manual;
        if(!idle)return MountStep.Wait;
        idleAt??=now;
        if(now-idleAt<(mode==MountPhase.Off?750:500))return MountStep.Wait;
        if(mode==MountPhase.Off){Pending=false;return MountStep.Ready;}
        sent=now;return MountStep.Dismount;
    }
}
