using System.Numerics;
using Lumina.Excel.Sheets;

namespace CrossSort;

// A coffer use is not idempotent. A timeout or an empty result is never
// permission to use a second box. Inventory evidence vetoes even a busy toast.
internal sealed class CofferUse
{
    private long? quietSince;
    private long earliest,sentAt,inventoryAt;
    private bool refused,changed;
    internal int Attempts {get;private set;}
    internal bool RetryPending=>refused && !changed && Attempts<3;
    internal bool Exhausted=>refused && !changed && Attempts>=3;
    internal void Closing(long now)=>earliest=now+1800;

    internal bool Ready(long now,bool idle)
    {
        if(!idle){quietSince=null;return false;}
        if(earliest==0)return true;
        quietSince??=now;
        return now>=earliest && now-quietSince.Value>=1000;
    }

    internal void Sent(long now,long lastChange)
    {
        Attempts++;
        sentAt=now;
        inventoryAt=lastChange;
        quietSince=null;
        refused=false;
    }

    internal bool Rejected(long now,string text)
    {
        if(Attempts==0 || refused || changed || now<sentAt || now-sentAt>1800 ||
           text.Trim().TrimEnd('。','！','!','.') is not ("现在无法操作" or "现在无法进行该操作" or
           "现在无法进行此操作" or "现在无法使用道具" or "当前无法操作" or "当前无法进行该操作" or
           "现在无法使用该指令" or "当前状态下无法进行该操作" or "当前状态下无法使用" or
           "当前状态无法使用" or "无法进行操作" or "当前状态无法执行" or "当前状态下无法进行操作" or
           "当前状态下无法完成该操作" or "现在无法使用"))return false;
        refused=true;
        earliest=now+(Attempts==1?2500:4000);
        return true;
    }

    internal bool Retry(long now,long lastChange,bool sourcePresent,bool anyDrop,bool idle)
    {
        changed|=!sourcePresent || anyDrop || lastChange!=inventoryAt;
        return RetryPending && Ready(now,idle);
    }
}

internal enum ReopenDecision { Wait, Interact, Manual }
internal sealed class CabinetReopen(long openedAt)
{
    internal int Attempts {get;private set;}
    internal bool Responded {get;private set;}
    internal long SentAt {get;private set;}
    internal long OpenedAt=>openedAt;
    private long? idleSince;
    internal void ObserveResponse(){if(Attempts!=0)Responded=true;}

    // Movement is allowed between boxes. Reopening additionally requires a stationary player.
    internal bool Settled(long now,float actionLock,bool pending,long inventoryAt,bool busy)
    {
        if(!float.IsFinite(actionLock) || actionLock!=0 || pending || busy){idleSince=null;return false;}
        idleSince??=now;
        return now-openedAt>=1600 && now-inventoryAt>=900 && now-idleSince>=750;
    }

    // Count only cabinet requests. Opening a coffer and storing an item are
    // irreversible and must never be routed through this retry.
    internal ReopenDecision Check(long now,float actionLock,bool pending,long inventoryAt,bool busy)
    {
        if(busy)ObserveResponse();
        bool settled=Settled(now,actionLock,pending,inventoryAt,busy);
        if(Attempts>0)
        {
            if(now-SentAt<4500)return ReopenDecision.Wait;
            if(Responded || Attempts>=2)return ReopenDecision.Manual;
        }
        if(!settled)
            return ReopenDecision.Wait;
        Attempts++;
        SentAt=now;
        idleSince=null;
        return ReopenDecision.Interact;
    }
}

internal static class CabinetDurability
{
    internal const int Full=30000;
    internal static bool NeedsRepair(ushort condition)=>condition<Full;
    internal static int Percent(ushort condition)=>100*condition/Full;
    internal static bool Rejected(string text)=>text.Contains("耐久") && text.Contains("收藏柜");
    internal static bool CanDeferRejected(bool? registered,GearPiece? expected,GearPiece? live)=>
        registered==false && expected is {} item && live is {} actual && NeedsRepair(actual.Condition) &&
        (item with {Condition=actual.Condition})==actual;
}

// Only a deliberate interaction in an approved storage job arms this prompt.
// A manual click, or the same menu lingering after a callback, is never answered.
internal sealed class CabinetDialog
{
    private ulong actor;
    internal bool Pending=>actor!=0;
    internal void Disarm()=>actor=0;
    internal void Begin(ulong id)=>actor=id!=0?id:throw new InvalidOperationException("无法核对收藏柜目标。");
    internal int Select(ulong target,string[] labels)
    {
        if(!Pending)return -1;
        ulong expected=actor;actor=0;
        int deposit=Array.IndexOf(labels,"放入道具");
        if(expected!=target || labels.Length!=3 || deposit<0 || !labels.Contains("取出道具") || !labels.Contains("取消"))
            throw new InvalidOperationException("收藏柜目标或菜单不符，未做选择。");
        return deposit;
    }
}

internal sealed record InnStop(uint City,uint Crystal,uint Room,uint Npc,uint Warp,Vector3 Position,string Entry)
{
    // CN WarpInn menus. The map anchor is only used until the actual actor is visible.
    internal static readonly InnStop[] All=[
        new(132,2,179,1000102,131080,new(24,-8,100),"去客房"),
        new(128,8,177,1000974,131079,new(15,40,12),"去客房"),
        new(130,9,178,1001976,131081,new(27,7,-81),"去客房"),
        new(418,70,429,1011193,131204,new(84,15,31),"去客房"),
        new(628,111,629,1018981,131245,new(-86,19,-201.5f),"去客房"),
        new(819,133,843,1027231,131316,new(65,2,250),"移动到休息室"),
        new(962,182,990,1037293,131401,new(-97,4,2),"移动到休息室"),
        new(1185,216,1205,1048375,131576,new(-167,-15,208),"去船头小屋")];

    // Teleport coordinates share a frame only within the same relay.
    internal static long Distance(TerritoryTypeTelepo? from,TerritoryTypeTelepo? to)
    {
        if(from is not {} a || to is not {} b || a.Relay.RowId!=b.Relay.RowId ||
           a.X==0 && a.Y==0 || b.X==0 && b.Y==0)return long.MaxValue;
        long dx=a.X-b.X,dy=a.Y-b.Y;
        return dx*dx+dy*dy;
    }

    internal static InnStop? Choose(uint start,IReadOnlyDictionary<uint,uint> prices,bool network,
        Func<uint,bool> sameRegion,int budget,Func<uint,long> distance)
    {
        if(All.Any(x=>x.Room==start))return null;
        var local=All.FirstOrDefault(x=>x.City==start || start==129 && network && x.City==128);
        if(local!=null)return local;
        return All.Where(x=>(x.City!=128 || network) && prices.ContainsKey(x.Crystal))
            .OrderByDescending(x=>prices[x.Crystal]<=budget)
            .ThenBy(x=>distance(x.City)).ThenByDescending(x=>sameRegion(x.City)).ThenBy(x=>prices[x.Crystal]).FirstOrDefault();
    }
}

// A job coffer is unique on the character. Approve independent source cells
// together, but plan each additional copy against an empty place for that ID.
internal static class CabinetCopies
{
    internal static Cell[] Available(GearAdvice box,List<Store> scope)
    {
        if(!box.ByJob)return GearOrder.Sources(box,null,scope);
        var bag=scope.Single(s=>s.Key=="bag");
        var local=bag.Slots.Count(x=>x?.Id==box.Id);
        if(local>1 || local==1 && bag.Slots.Any(x=>x?.Id==box.Id && (x.Locked || x.Hq || x.Count!=1)))return [];
        return scope.OrderBy(s=>s.Key=="bag"?0:s.Key=="bird"?1:2)
            .SelectMany(s=>s.Slots.Select((x,i)=>(x,cell:new Cell(s.Key,i))))
            .Where(t=>t.x is {Locked:false,Hq:false,Count:1} && t.x.Id==box.Id)
            .Select(t=>t.cell).ToArray();
    }

    internal static List<Store> AfterFirst(List<Store> scope,uint box)=>scope.Select(s=>s.Key=="bag"?
        s with{Slots=s.Slots.Select(x=>x?.Id==box?null:x).ToArray()}:s).ToList();

    internal static GearOrder[] Assign(GearAdvice box,List<uint> targets,List<Store> scope,
        IReadOnlyDictionary<(uint Box,uint Target),Cell> pinned)
    {
        var sources=Available(box,scope);
        if(!box.ByJob || targets.Count>sources.Length || targets.Distinct().Count()!=targets.Count)
            throw new InvalidOperationException("箱子数量不足或选择了重复产物，请检查职业选择。");
        var reserved=new HashSet<Cell>();
        foreach(uint id in targets)
            if(pinned.TryGetValue((box.Id,id),out var cell) && (!sources.Contains(cell) || !reserved.Add(cell)))
                throw new InvalidOperationException("指定箱子已变化或重复，请重新选择来源。");
        List<GearOrder> lines=[];
        var jobs=new HashSet<string>();
        foreach(uint id in targets)
        {
            var use=box.Uses.FirstOrDefault(u=>u.Id==id && u.Cabinet!=null);
            if(use?.OpeningJob is not {} job || !jobs.Add(job))
                throw new InvalidOperationException("每个箱子需选择不同的开箱职业。");
            if(!pinned.TryGetValue((box.Id,id),out var from))
            {
                from=sources.First(s=>!reserved.Contains(s));
                reserved.Add(from);
            }
            if((from.Key=="bag")!=(lines.Count==0 && sources[0].Key=="bag"))
                throw new InvalidOperationException("需要先使用背包内的同名箱子。");
            lines.Add(GearOrder.Create(box,use,null,null,lines.Count==0?scope:AfterFirst(scope,box.Id),from));
        }
        return lines.ToArray();
    }

    internal static Schedule Pickup(GearOrder order,Stack?[] bag)
    {
        if(!order.Source.ByJob || order.From.Key=="bag" || order.Pickup is not {} approved ||
           bag.Any(s=>s?.Id==order.Item.Id) || bag.Count(s=>s==null)<1+CabinetBatch.Required(order))
            throw new InvalidOperationException("上一箱仍在背包或空位不足，未取下一箱。");
        var remote=approved.Before[order.From.Key];
        if(remote[order.From.Slot]!=order.Item)throw new InvalidOperationException("已确认的来源格不符。");
        return GearOrder.Pickups([order],[new("bag","背包",bag,default),
            new(order.From.Key,"",remote,default)],CabinetBatch.Required(order))!;
    }
}

internal sealed record CabinetBatch(GearOrder[] Lines,string[] Skipped,Schedule? Pickup)
{
    // A whole set replaces its box. Reserve space for ALL results, including
    // items that the cabinet cannot take. Job-specific boxes need a scratch slot.
    internal static int Required(GearOrder o)=>!o.Source.Box?0:
        o.Source.ByJob?1:Math.Max(0,o.Source.Known-1);

    internal int CachedBoxes {get;init;}
    internal string? InitialJob {get;init;}
    internal static bool NeedsSwitch(GearOrder box,string? job)=>
        box.Source.ByJob && (box.Target.OpeningJob==null || box.Target.OpeningJob!=job);

    // Later copies run FIFO after the initial plan. A job equipped right now
    // can still require a saved set if another coffer changes jobs first.
    internal void CheckSwitches(IEnumerable<GearOrder> later,string current,Func<GearUse,string> blocked)
    {
        string job=current;
        foreach(var order in Lines.Concat(later))
        {
            if(!NeedsSwitch(order,job))continue;
            string next=order.Target.OpeningJob??throw new InvalidOperationException("无法确定开箱职业。");
            if(blocked(order.Target) is {Length:>0} why)
                throw new InvalidOperationException($"开箱计划需要从{job}切换到{next}，{why}。请调整开箱顺序或套装。若前面的装备已收录，请先开柜同步再重新规划。");
            job=next;
        }
    }

    // Move only the first fitting set of confirmed boxes ahead of loose gear.
    // The pickup schedule and its space reservation stay unchanged.
    internal CabinetBatch WithCache(int freeBeforePickup,Func<GearOrder,bool> clear)
    {
        int free=freeBeforePickup-Lines.Count(o=>o.From.Key!="bag");
        var boxes=Lines.Where(o=>o.Source.Box).ToArray();
        int count=0;
        string? waveJob=InitialJob;
        foreach(var o in boxes)
        {
            if(!clear(o) || free<Required(o) || count>0 && NeedsSwitch(o,waveJob))break;
            if(o.Source.ByJob)waveJob=o.Target.OpeningJob;
            if(!o.Source.ByJob)free-=Required(o);
            count++;
        }
        if(count==0)return this;
        return this with {CachedBoxes=count,Lines=[..boxes.Take(count),..Lines.Where(o=>!o.Source.Box),..boxes.Skip(count)]};
    }

    internal int[] EstimateWaves(int freeBeforePickup)
    {
        int free=freeBeforePickup-Lines.Count(o=>o.From.Key!="bag");
        int[] wave=new int[Lines.Length];
        int number=0,pending=0;
        string? waveJob=InitialJob;
        for(int i=0;i<Lines.Length;i++)
        {
            var o=Lines[i];
            if(!o.Source.Box){free+=pending+1;pending=0;continue;}
            if(pending==0 || i==CachedBoxes || free<Required(o) || NeedsSwitch(o,waveJob))
            {
                free+=pending;pending=0;number++;
            }
            if(o.Source.ByJob)waveJob=o.Target.OpeningJob;
            wave[i]=number;
            if(!o.Source.ByJob)free-=Required(o);
            pending+=o.Outputs.Length;
        }
        return wave;
    }

    internal static CabinetBatch Plan(IEnumerable<GearOrder> orders,List<Store> scope,List<string> skipped,string? currentJob=null)
    {
        int free=scope.Single(x=>x.Key=="bag").Slots.Count(x=>x==null);
        int pulls=0,extra=0,leftovers=0;
        HashSet<uint> sources=[],outputs=[];
        List<GearOrder> rows=[];
        foreach(var o in orders.OrderBy(x=>x.Source.Box).ThenByDescending(x=>x.Target.OpeningJob==currentJob).ThenBy(x=>x.Target.OpeningJob))
        {
            int take=o.From.Key=="bag"?0:1;
            int room=Math.Max(extra,leftovers+Required(o));
            string why=o.Item.Hq || o.Leve!=null || o.Outputs.Length==0 || o.Outputs.Any(x=>x.Cabinet==null)
                ?"仅批量收纳普通品质，请单件核对":
                sources.Contains(o.Item.Id) || o.Outputs.Any(x=>outputs.Contains(x.Id))?"清单已有相同装备":
                pulls+take+room>free?"取件或开箱空位不足":"";
            if(why!=""){skipped.Add(o.Target.Name+" · "+why);continue;}
            // A skipped box still occupies its slot. Never count on freeing it.
            if(o.Source.Box && !o.Source.ByJob)leftovers+=Math.Max(0,o.Source.Known-o.Outputs.Length-1);
            pulls+=take;extra=room;rows.Add(o);sources.Add(o.Item.Id);
            outputs.UnionWith(o.Outputs.Select(x=>x.Id));
        }
        return new(rows.ToArray(),skipped.ToArray(),GearOrder.Pickups(rows,scope,extra)){InitialJob=currentJob};
    }
}

// Index always points at the first unprocessed deposit. Opening runs ahead
// of it within the first confirmed cache prefix or a live cabinet check.
internal sealed class CabinetRun(CabinetBatch plan)
{
    internal readonly CabinetBatch Plan=plan;
    private Queue<GearOrder> later=new();
    internal int Round {get;private set;}=1;
    internal int RoundCount=>Round+later.Count;
    internal void ScheduleCopies(GearOrder[] copies)
    {
        if(Index!=0 || Wave!=0 || Round!=1 || later.Count!=0)throw new InvalidOperationException("不能改动已开始的计划。");
        var all=Plan.Lines.Concat(copies).ToArray();
        if(copies.Any(c=>!c.Source.ByJob || c.From.Key=="bag" || c.Pickup==null ||
                !Plan.Lines.Any(p=>p.Item.Id==c.Item.Id)) ||
           all.Select(o=>o.From).Distinct().Count()!=all.Length ||
           all.SelectMany(o=>o.Outputs).GroupBy(u=>u.Id).Any(g=>g.Count()>1))
            throw new InvalidOperationException("同名箱子的来源或产物不唯一。");
        later=new(copies);
    }

    internal CabinetRun? FollowingRound()
    {
        if(Index!=Plan.Lines.Length || PendingCount!=0 || Depositing)
            throw new InvalidOperationException("本轮尚未完成，不能再取箱子。");
        if(!later.TryDequeue(out var next))return null;
        var result=new CabinetRun(new([next],Plan.Skipped,next.Pickup))
        {
            later=this.later,Round=Round+1,Stored=Stored,Skipped=Skipped,
            Deferred=Deferred,Duplicates=Duplicates,Wave=Wave
        };
        later=new();
        return result;
    }
    internal int Index {get;private set;}
    internal int Skipped {get;private set;}
    internal int Stored {get;private set;}
    internal int Deferred {get;private set;}
    internal int Duplicates {get;private set;}
    internal bool CachedWave {get;private set;}
    internal int Wave {get;private set;}
    internal GearOrder Current=>Plan.Lines[Index];
    private readonly Dictionary<uint,GearPiece> sources=[];
    private readonly Queue<GearPiece[]> pending=new();
    private int checkedEnd;
    private uint window;
    internal int PendingCount=>pending.Count;
    internal int PendingPieces=>pending.Sum(x=>x.Length);
    internal bool Depositing {get;private set;}
    internal int OpenIndex=>Index+pending.Count;

    internal bool Bind(GearPiece piece)=>!piece.Hq && Plan.Lines.Skip(Index).Any(o=>o.Item.Id==piece.Id) &&
        (sources.TryAdd(piece.Id,piece) || sources[piece.Id]==piece);

    internal bool TryCachedStart(Func<GearOrder,bool> clear)
    {
        if(Plan.CachedBoxes==0 || Index!=0 || Wave!=0 || pending.Count!=0)return false;
        int end=0;
        while(end<Plan.CachedBoxes && Plan.Lines[end].Source.Box &&
              sources.ContainsKey(Plan.Lines[end].Item.Id) && clear(Plan.Lines[end]))end++;
        if(end==0)return false;
        checkedEnd=end;
        CachedWave=true;
        Wave++;
        return true;
    }

    internal void CheckWindow(Func<GearOrder,bool> clear)
    {
        if(pending.Count!=0 || !Current.Source.Box)throw new InvalidOperationException("尚有装备未收纳。");
        CachedWave=false;
        checkedEnd=Index;
        while(checkedEnd<Plan.Lines.Length)
        {
            var box=Plan.Lines[checkedEnd];
            if(!box.Source.Box || !clear(box))break;
            checkedEnd++;
        }
        if(checkedEnd==Index)throw new InvalidOperationException("收藏柜状态或箱子已变化。");
        Wave++;
    }

    internal GearOrder? NextBox(int free)
    {
        if(Depositing || OpenIndex>=checkedEnd)return null;
        var next=Plan.Lines[OpenIndex];
        return free>=CabinetBatch.Required(next)?next:null;
    }

    // With verified drops outstanding, a gearset change must wait until deposit.
    internal GearOrder? ContinueBox(int free,string? currentJob)=>
        NextBox(free) is {} box && !CabinetBatch.NeedsSwitch(box,currentJob)?box:null;

    internal GearOrder? WalkingCandidate(int free,string? currentJob)=>
        CachedWave?ContinueBox(free,currentJob):null;

    internal void Received(GearOrder order,GearPiece[] live)
    {
        if(!ReferenceEquals(NextBox(int.MaxValue),order) || !sources.ContainsKey(order.Item.Id) ||
           live.Any(x=>x.Hq) || !order.Outputs.Select(x=>x.Id).SequenceEqual(live.Select(x=>x.Id)))
            throw new InvalidOperationException("开箱产物与清单不一致。");
        pending.Enqueue(live.ToArray());
    }

    internal bool Unchanged(Func<GearOrder,GearPiece[]> read)
    {
        int i=Index;
        foreach(var pieces in pending)
            if(!pieces.SequenceEqual(read(Plan.Lines[i++])))return false;
        return true;
    }

    internal void BeginDeposit()
    {
        if(pending.Count==0)throw new InvalidOperationException("没有已核实的开箱产物。");
        Depositing=true;
    }

    internal bool Allows(GearOrder order,GearAction action,int stored,GearPiece[] live,uint addon)
    {
        if(Index>=Plan.Lines.Length || !sources.TryGetValue(order.Item.Id,out var src) || live.Length==0)return false;
        if(action==GearAction.Open)return ReferenceEquals(NextBox(int.MaxValue),order) &&
            stored==0 && live.Length==1 && live[0]==src;
        if(!ReferenceEquals(Current,order) || action!=GearAction.Store || addon==0 ||
           window!=0 && window!=addon || order.Source.Box && !Depositing)return false;
        GearPiece[] expected=order.Source.Box?pending.Peek():[src];
        if((uint)stored>=expected.Length || !expected.AsSpan(stored).SequenceEqual(live))return false;
        window=addon;
        return true;
    }

    internal bool Advance(bool skip,int deferred=0,int duplicates=0)
    {
        if(duplicates<0 || duplicates>0 && (!CachedWave || !Depositing || skip) ||
           deferred<0 || deferred+duplicates>Current.Outputs.Length || skip && deferred!=0)
            throw new InvalidOperationException("待修件数与确认清单不符。");
        if(pending.Count!=0 && (skip || !Depositing) || Current.Source.Box && !skip && pending.Count==0)
            throw new InvalidOperationException("本批开箱与收纳进度不一致。");
        Deferred+=deferred;
        Duplicates+=duplicates;
        if(skip)Skipped++;
        else Stored+=Current.Outputs.Length-deferred-duplicates;
        if(pending.Count!=0)pending.Dequeue();
        if(pending.Count==0){window=0;checkedEnd=0;Depositing=false;CachedWave=false;}
        return ++Index<Plan.Lines.Length;
    }
}
