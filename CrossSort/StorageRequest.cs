using System.Globalization;

namespace CrossSort;

// A UI preview, its confirmed execution and an IPC request each have their own lifetime.
internal class StorageBirdWindow
{
    internal virtual bool Active=>true;
    internal bool OpenedBird {get;private set;}
    private uint birdWindow;
    private bool birdClosing;
    internal string BirdHint=>OpenedBird?"请核对库存，若鸟包仍打开，请手动关闭。":"";

    // Bind only after our own Show. A missing or replaced window ends
    // ownership, even if another saddlebag appears before cancellation.
    internal void BeginBird()
    {
        OpenedBird=true;birdWindow=0;birdClosing=false;
    }
    internal bool ObserveBird(uint visibleId)
    {
        if(!OpenedBird || birdClosing)return true;
        if(birdWindow==0)birdWindow=visibleId;
        if(visibleId==birdWindow)return true;
        birdClosing=true;
        return false;
    }
    internal bool ClaimBirdClose(uint id,bool safe,bool pending)
    {
        if(!Active || !OpenedBird || birdClosing || id==0 || id!=birdWindow || !safe || pending)return false;
        birdClosing=true;
        return true;
    }
    internal void BirdClosed()=>OpenedBird=false;
}

// Storage.V1 is deliberately limited to whole-stack deposits and local merges.
// The caller can specify neither a destination nor a withdrawal/quantity rule.
internal sealed class StorageRequest:StorageBirdWindow
{
    private StorageRequest(string id,ulong owner,int target)
    {
        Id=id;Owner=owner;Goal=QuickGoal.Space(target);
    }

    internal string Id {get;}
    internal ulong Owner {get;}
    internal QuickGoal Goal {get;}
    internal int Predicted {get;private set;}=-1;
    internal int Free {get;private set;}=-1;
    internal string? Result {get;private set;}
    internal override bool Active=>Result==null;
    private uint zone;
    private long expires;

    internal static StorageRequest? Parse(string? raw,ulong owner)
    {
        if(owner==0 || raw is not {Length:>=36 and <=57})return null;
        var p=raw.Split('|');
        if(p.Length!=3 || p[0].Length!=32 || !Guid.TryParseExact(p[0],"N",out var id) || id==Guid.Empty ||
            p[1].Length is <1 or >20 || !p[1].All(char.IsAsciiDigit) ||
            !ulong.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out var user) || user!=owner ||
            p[2].Length is <1 or >3 || !p[2].All(char.IsAsciiDigit) ||
            !int.TryParse(p[2],NumberStyles.None,CultureInfo.InvariantCulture,out var target) || target is <1 or >140)return null;
        return new(p[0],owner,target);
    }

    // A no-op can finish without a transfer tick. Fence both sides of the
    // read so an in-flight withdrawal cannot count as a free bag slot.
    internal static Stack?[]? ReadStableBag(Func<bool> busy,Func<long> stamp,Func<Stack?[]?> read)
    {
        if(busy())return null;
        long before=stamp();
        var slots=read();
        return slots is {Length:140} && !busy() && stamp()==before?slots:null;
    }

    internal static string Failed(string reason)=>"failed|-1|-1|"+reason;
    private string Reply(string state,string reason="")=>
        FormattableString.Invariant($"{state}|{Free}|{Predicted}|{reason}");
    internal string Status=>Result??Reply("running");
    internal string Preview()=>Reply("preview",Predicted<0?"需要实读仓库后才能估算。":
        Predicted<Goal.FreeSlots?"受保护物品或可用仓位限制。":"");
    internal void Start(uint territory,long now,int free)
    {
        zone=territory;expires=now+5000;Free=free;
    }
    internal bool Check(ulong owner,uint territory,long now,bool renew=false)
    {
        if(!Active || owner!=Owner || territory!=zone || now>=expires)return false;
        if(renew)expires=now+5000;
        return true;
    }
    internal string Stop(bool cancelled,string reason)
    {
        if(Result!=null)return Result;
        Free=-1; // A pending command may have changed the last known quantity.
        reason=reason.Replace('|','｜').ReplaceLineEndings(" ")+BirdHint;
        return Result=Reply(cancelled?"cancelled":"failed",reason);
    }
    internal string Finish(int actual)
    {
        if(Result!=null)return Result;
        if(actual is <0 or >140 || actual!=Predicted)return Stop(false,"最终背包与预览不符，请重新读取。");
        Free=actual;
        return Result=actual>=Goal.FreeSlots?Reply("succeeded"):Reply("partial","受保护物品或可用仓位限制。");
    }

    internal Schedule Validate(List<Store> scope,Plan plan)
    {
        if(plan.Goal!=Goal || plan.Inbound==null || plan.KitPickups!=null)
            throw new InvalidOperationException("未生成只存不取的腾空计划。");
        var path=TransferPlanner.Build(scope,plan);
        int before=path.Before["bag"].Count(x=>x==null);
        int after=path.Goal["bag"].Count(x=>x==null);
        if(path.HasDeposits || path.Visits.SelectMany(v=>v.Moves).Any(m=>
               m.From.Key!="bag" || m.Split!=0 || m.To.Key=="bag" && !m.Merging) ||
           after-before!=path.Count || after>Math.Max(Goal.FreeSlots,before))
            throw new InvalidOperationException("腾空计划包含额外操作。");
        Free=before;Predicted=after;
        return path;
    }
}
