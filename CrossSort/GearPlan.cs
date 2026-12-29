using Lumina.Excel.Sheets;
using System.Numerics;

namespace CrossSort;

public enum GearNavigation { Auto, Navex, Vnavmesh, Manual }

public sealed partial class Options
{
    public GearNavigation GearPath {get;set;}
    public HashSet<uint> ProtectedGear {get;set;}=[];
    internal bool GearProtected(uint id)=>ProtectedGear.Contains(id) || Rules.ContainsKey(id) || Handy.Contains(id);

    // Equipment handling can consume the last copy. Re-evaluate this at
    // confirmation and dispatch, including when the copy is still in a dresser.
    internal bool GearReserved(uint id,SupplyTree? supply=null,IReadOnlySet<uint>? temporary=null)
    {
        if(GearProtected(id) || temporary?.Contains(id)==true || Targets.ContainsKey(id) ||
           supply?.Needs.GetValueOrDefault(id)>0 || supply?.Required.GetValueOrDefault(id)>0)return true;
        if(NoBag.Contains(id))return false;
        if(StockBands.GetValueOrDefault(id) is {Valid:true})return true;
        foreach(var kit in Kits)
            if(kit.Items.ContainsKey(id) && Enabled(kit))return true;
        return false;
    }
}

internal enum GearAction { Open, HandIn, Store }

internal readonly record struct GearPiece(uint Id,int Container,int Slot,bool Hq,ulong Crafter,
    ushort Condition,ushort Bond);

internal readonly record struct GearContext(GearAction Action,ulong Owner,uint Zone,ulong Actor,
    uint Job,uint Leve,uint CabinetWindow);

// Bound to one live operation. Never serialize consent or transfer it to
// another job. A cabinet batch may only advance through its original suffix.
internal sealed class GearApproval(GearContext context,GearPiece[] pieces,long started)
{
    internal GearAction Action=>context.Action;
    internal readonly GearPiece[] Pieces=pieces.ToArray();
    internal readonly long Expires=started+60000;
    internal bool Acknowledged;
    internal bool Approved {get;private set;}
    internal bool CanConfirm(long now)=>!Approved && Acknowledged && now>=started+1000 && now<Expires;
    internal bool Confirm(long now)
    {
        if(!CanConfirm(now))return false;
        Approved=true;
        return true;
    }
    internal bool Matches(GearContext current,GearPiece[] live,int stored,long now)=>
        current==context && now<Expires && live.Length>0 &&
        (stored==0 || Approved && Action==GearAction.Store) &&
        (uint)stored<Pieces.Length && Pieces.AsSpan(stored).SequenceEqual(live);
}

internal sealed record GearDestination(uint Actor,string Name,uint Territory,Vector3 Position);
internal sealed record GearOrder(GearAdvice Source,GearUse Target,GearLeve? Leve,GearUse[] Outputs,
    GearDestination? Destination,Cell From,Stack Item,Schedule? Pickup)
{
    // Wait for both sides of each asynchronous operation. A disappearing
    // source alone is never a reason to send the next action or retry.
    internal bool OpenVerified(bool sourcePresent,Func<uint,bool> received)=>
        Source.Box && !sourcePresent && Outputs.Length>0 && Outputs.All(x=>received(x.Id));
    internal bool HandInVerified(bool accepted,bool itemPresent)=>
        Leve!=null && !accepted && !itemPresent;
    internal bool StoredVerified(int index,bool? registered,bool itemPresent)=>
        Leve==null && (uint)index<Outputs.Length && registered==true && !itemPresent;

    public static GearNavigation Choose(GearNavigation preference,bool navex,bool vnav)=>
        preference switch
        {
            GearNavigation.Auto or GearNavigation.Navex when navex=>GearNavigation.Navex,
            GearNavigation.Auto or GearNavigation.Vnavmesh when vnav=>GearNavigation.Vnavmesh,
            _=>GearNavigation.Manual
        };

    // For production leves LevelLevemete points to the delivery actor.
    // Validate its CraftLeveClient handler (0xE0000), not the issuer's dialogue.
    internal static GearDestination? Receiver(Leve leve,Func<uint,ENpcBase?> actor,Func<uint,string> name)
    {
        if(leve.LevelLevemete.ValueNullable is not {} p || p.Territory.RowId==0 ||
           actor(p.Object.RowId) is not {} npc || !npc.ENpcData.Any(x=>x.RowId==0xE0000))return null;
        return new(npc.RowId,name(npc.RowId),p.Territory.RowId,new(p.X,p.Y,p.Z));
    }

    internal static Schedule? Pickups(IEnumerable<GearOrder> orders,List<Store> scope,int spare)
    {
        var confirmed=orders.ToArray();
        var remote=confirmed.Where(o=>o.From.Key!="bag").GroupBy(o=>o.From.Key).ToArray();
        if(remote.Length==0)return null;
        var keys=remote.Select(g=>g.Key).Append("bag").ToHashSet();
        var before=scope.Where(s=>keys.Contains(s.Key)).ToDictionary(s=>s.Key,s=>s.Slots.ToArray());
        var goal=Schedule.Copy(before);
        List<Batch> visits=[];
        foreach(var group in remote)
        {
            List<Transfer> moves=[];
            foreach(var o in group)
            {
                var move=new Transfer(o.From,new("bag",Array.IndexOf(goal["bag"],null)),o.Item,null);
                move.Apply(goal);moves.Add(move);
            }
            visits.Add(new(group.Key,moves));
        }
        return new(before,goal,visits,spare)
        {
            OnDemand=true,
            GearIds=confirmed.SelectMany(o=>o.Outputs.Select(x=>x.Id).Append(o.Item.Id)).ToHashSet()
        };
    }

    // Only one coffer is consumed. A copy already in the bag must take
    // precedence, since taking another could violate the game's unique flag.
    internal static Cell[] Sources(GearAdvice source,GearLeve? task,List<Store> scope)
    {
        var matches=scope.SelectMany(s=>s.Slots.Select((x,i)=>(s.Key,i,x))).Where(r=>r.x?.Id==source.Id).ToArray();
        if(matches.Length>1)
        {
            if(!source.Box || task!=null)return [];
            var bag=matches.Where(r=>r.Key=="bag").ToArray();
            if(bag.Length>1)return [];
            if(bag.Length==1)matches=bag;
            else matches=matches.Where(r=>r.x is {Hq:false}).OrderByDescending(r=>r.Key=="bird").ToArray();
        }
        return matches.Where(r=>r.x is {Locked:false,Count:1}).Select(r=>new Cell(r.Key,r.i)).ToArray();
    }

    internal bool SourceCurrent(List<Store> scope)=>Sources(Source,Leve,scope).Contains(From) &&
        scope.Single(s=>s.Key==From.Key).Slots[From.Slot]==Item;

    internal static GearOrder Create(GearAdvice source,GearUse target,GearLeve? task,
        GearDestination? destination,List<Store> scope,Cell? preferred=null)
    {
        if(!source.Uses.Contains(target) || source.Box && (source.Known==0 || source.ByJob && target.OpeningJob==null))
            throw new InvalidOperationException("无法确定开箱职业或产物。");
        if(task!=null && (!target.Leves.Contains(task) || task.Amount!=1 || task.Rounds!=1 || destination==null))
            throw new InvalidOperationException("仅支持收货人明确、单件单轮的制作理符。");
        if(task==null && target.Cabinet==null)throw new InvalidOperationException("该物品不能存入收藏柜。");
        var outputs=source.Box && !source.ByJob && task==null?
            source.Uses.Where(x=>x.Cabinet!=null).ToArray():[target];
        var bag=scope.Single(s=>s.Key=="bag").Slots;
        var candidates=Sources(source,task,scope);
        if(candidates.Length==0)
            throw new InvalidOperationException("没有可核实的单件来源，请检查锁定、数量和背包内同名物品。");
        var from=preferred??candidates[0];
        if(!candidates.Contains(from))throw new InvalidOperationException("指定的来源格已变化，请返回重新选择。");
        var item=scope.Single(s=>s.Key==from.Key).Slots[from.Slot]!;
        int free=Array.IndexOf(bag,null);
        int required=Math.Max(source.Box?(source.ByJob?2:source.Known)-1:0,0)+(from.Key=="bag"?0:1);
        if(bag.Count(s=>s==null)<required)
            throw new InvalidOperationException($"背包需要至少 {required} 个空格。");
        Schedule? pickup=null;
        if(from.Key!="bag")
        {
            Dictionary<string,Stack?[]> before=new() {["bag"]=bag,[from.Key]=scope.Single(s=>s.Key==from.Key).Slots};
            var goal=Schedule.Copy(before);
            var move=new Transfer(from,new("bag",free),item,null);
            move.Apply(goal);
            pickup=new(Schedule.Copy(before),goal,[new(from.Key,[move])],required-1)
            {OnDemand=true,GearIds=outputs.Select(x=>x.Id).Append(item.Id).ToHashSet()};
        }
        return new(source,target,task,outputs,destination,from,item,pickup);
    }
}
