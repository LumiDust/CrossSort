using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Lumina.Excel.Sheets;
using Telepo=FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo;
using State=FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;

namespace CrossSort;

public sealed partial class Plugin
{
    private GearJourney? leveTrip,singleTrip;
    private GearPick? travelPick;
    private bool singleTravelConsent;

    // Draw and the crafting hooks can run before the navigation tick. Don't
    // reset their owner during a confirmed transfer's short loading gap.
    private bool LoadingTransfer(ulong who,long now)
    {
        var transfer=gearJob?.Transfer??bellTransit?.Transfer;
        return transfer is {} leg && leg.Owner==character && client.IsLoggedIn &&
            !condition[ConditionFlag.LoggingOut] &&
            leg.Check(now,who,client.TerritoryType,MapLoading())==MapPresence.Loading;
    }

    private bool MapLoading()=>condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51) ||
        objects.LocalPlayer==null;

    // A missing IPC response during an active Lifestream hop is not an
    // acknowledgement. Keep the existing deadline and never resend the hop.
    private unsafe bool AwaitingTeleport(GearTravel via)=>
        (via==GearTravel.Lifestream?PartnerFlag("Lifestream.IsBusy")!=false:LifeBusy()) ||
        Telepo.Instance()==null || Telepo.Instance()->ActiveTeleportRequest;

    private static unsafe Dictionary<uint,uint> TravelFares()
    {
        var tp=Telepo.Instance();
        Dictionary<uint,uint> fares=[];
        if(tp==null || tp->ActiveTeleportRequest || tp->UpdateAetheryteList()==null)return fares;
        foreach(ref readonly var entry in tp->TeleportList)
            if(entry.SubIndex==0 && entry.AetheryteId!=0 && entry.Ward==0 && entry.Plot==0)
                fares[entry.AetheryteId]=entry.IsFreeAetheryte?0:entry.GilCost;
        return fares;
    }

    private bool LifeTravelReady()=>pi.GetIpcSubscriber<uint,byte,bool>("Lifestream.Teleport").HasFunction &&
        pi.GetIpcSubscriber<bool>("Lifestream.IsBusy").HasFunction;
    private bool LifeNetworkReady()=>pi.GetIpcSubscriber<uint,bool>("Lifestream.AethernetTeleportById").HasFunction &&
        pi.GetIpcSubscriber<uint>("Lifestream.GetActiveAetheryte").HasFunction;

    private static IEnumerable<(int,GearDestination)> LeveStops(LeveBatch batch)
    {
        for(int i=0;i<batch.Lines.Length;i++)
        {
            var line=batch.Lines[i];
            if(!line.Accepted)yield return (2*i,line.Issuer!);
            yield return (2*i+1,line.Order.Destination!);
        }
    }

    private unsafe GearJourney PlanTrip(IEnumerable<(int Stage,GearDestination Destination)> goals)
    {
        var stops=goals.ToArray();
        uint from=client.TerritoryType;
        var zones=stops.Select(s=>s.Destination.Territory).ToHashSet();
        if(zones.Contains(128))zones.Add(129);
        List<TravelPoint> points=[];
        bool life=false,local=false,upper=false;
        if(!demo && character!=0 && player.ContentId==character && settings.LeveTravel!=GearTravel.Manual &&
           stops.Any(x=>x.Destination.Territory!=from))
        {
            life=LifeTravelReady();local=life && LifeNetworkReady();
            var state=State.Instance();
            upper=state!=null && state->IsAetheryteUnlocked(41);
            var fares=TravelFares();
            var markers=data.GetSubrowExcelSheet<MapMarker>();
            foreach(var a in data.GetExcelSheet<Aetheryte>())
            {
                if(!zones.Contains(a.Territory.RowId) || !a.IsAetheryte || a.Invisible ||
                    !fares.TryGetValue(a.RowId,out var cost) || a.Map.ValueNullable is not {} map ||
                    map.SizeFactor==0 || map.MapMarkerRange==0)continue;
                foreach(var p in markers.GetRow(map.MapMarkerRange))
                {
                    if(p.DataType!=3 || p.DataKey.RowId!=a.RowId)continue;
                    points.Add(new(a.RowId,a.Territory.RowId,a.PlaceName.Value.Name.ToString(),
                        new((p.X-1024)*100f/map.SizeFactor-map.OffsetX,(p.Y-1024)*100f/map.SizeFactor-map.OffsetY),cost));
                    break;
                }
            }
        }
        return GearJourney.Build(from,settings,stops,points,life,local,upper);
    }

    private string ZoneLabel(uint zone)=>data.GetExcelSheet<TerritoryType>().GetRow(zone).PlaceName.Value.Name.ToString();
    private bool LifeBusy()=>PartnerFlag("Lifestream.IsBusy")==true;

    private unsafe bool AtCityCrystal(NavigationRun job,TravelHop hop)
    {
        if(!LifeNetworkReady() || State.Instance()==null || !State.Instance()->IsAetheryteUnlocked(hop.Point!.Id))
            throw new InvalidOperationException("城内传送网未解锁或接口不可用。");
        uint active=pi.GetIpcSubscriber<uint>("Lifestream.GetActiveAetheryte").InvokeFunc();
        var sheet=data.GetExcelSheet<Aetheryte>();
        var group=sheet.GetRow(hop.Point.Id).AethernetGroup;
        if(group==0)throw new InvalidOperationException("城内传送网信息不完整。");
        bool Usable(uint id)=>id!=0 && sheet.GetRowOrDefault(id) is {} node && node.Territory.RowId==hop.From &&
            node.AethernetGroup==group && State.Instance()->IsAetheryteUnlocked(id);
        if(Usable(active))
        {
            if(!job.Endpoint.Stopped)return true;
            StopGearPath(job);
            if(job is GearJob gear)gear.Next=Environment.TickCount64+700;
            else nextBellPoll=Environment.TickCount64+700;
            return false;
        }
        var loc=objects.LocalPlayer!.Position;
        var closest=objects.Where(o=>o.ObjectKind==ObjectKind.Aetheryte && Usable(o.BaseId))
            .MinBy(o=>Vector3.DistanceSquared(o.Position,loc));
        Vector3? crystal=closest?.Position;
        if(crystal==null)
        {
            // A shard may not have spawned yet. Only approach its map marker.
            // Lifestream must independently report an active node before transfer.
            var map=data.GetExcelSheet<TerritoryType>().GetRow(hop.From).Map.Value;
            if(map.TerritoryType.RowId==hop.From && map.SizeFactor>0)
            {
                foreach(var marker in data.GetSubrowExcelSheet<MapMarker>().GetRow(map.MapMarkerRange))
                {
                    if(marker.DataType!=3 && marker.DataType!=4)continue;
                    if(marker.DataType==3?!Usable(marker.DataKey.RowId):
                        !sheet.Any(a=>a.AethernetName.RowId==marker.DataKey.RowId && Usable(a.RowId)))continue;
                    Vector3 at=new((marker.X-1024)*100f/map.SizeFactor-map.OffsetX,loc.Y,
                        (marker.Y-1024)*100f/map.SizeFactor-map.OffsetY);
                    if(crystal==null || Vector3.DistanceSquared(at,loc)<Vector3.DistanceSquared(crystal.Value,loc))
                        crystal=at;
                }
            }
        }
        if(crystal==null || Vector3.DistanceSquared(crystal.Value,loc)<4)
        {
            if(job.Endpoint.Stopped)StopGearPath(job);
            job.Message="等待 Lifestream 识别城内以太之光。";return false;
        }
        ApproachGear(job,crystal.Value,"城内以太之光");
        return false;
    }

    private unsafe void BeginHop(GearJob job,GearDestination destination,long now)
    {
        var trip=job.Trip;
        int stage=job.Sequence is {} run?2*run.Index+(run.NeedsIssue?0:1):1;
        var hop=trip?.Next(stage,client.TerritoryType);
        if(trip==null || hop==null || hop.Via==GearTravel.Manual)
        {
            job.Message=$"请前往{ZoneLabel(destination.Territory)} · {destination.Name}，到达后自动继续。";return;
        }
        CheckGearProtection(job.Order);
        if(job.Sequence is {} sequence)
        {
            if(sequence.NeedsIssue==Accepted(job.Order.Leve!.Id) ||
               !sequence.Bind(BatchPiece(job.Order.Item.Id,false)))
                throw new InvalidOperationException("理符或装备箱状态有变化，未传送。");
        }
        else if(job.Repair is {} repair)ValidateRepairs(repair.Review);
        else CheckGearStart(job.Order,true);
        if(InventoryConflict() is {Length:>0} conflict)throw new InvalidOperationException(conflict);
        if(LifeBusy() || Telepo.Instance()==null || Telepo.Instance()->ActiveTeleportRequest)
        {job.Message="等待其他传送任务结束";return;}
        var point=hop.Point!;
        if(hop.Via==GearTravel.Lifestream && (!LifeTravelReady() || PartnerFlag("Lifestream.IsBusy")!=false))
            throw new InvalidOperationException("Lifestream 已不可用，未切换传送方式。");
        if(hop.Local && !AtCityCrystal(job,hop))return;
        if(NavigationBusy())
            throw new InvalidOperationException("有其他寻路任务，未传送。");
        uint fare=0;
        if(!hop.Local && !TravelFares().TryGetValue(point.Id,out fare))
            throw new InvalidOperationException("已确认的以太之光不再可用。");
        if(!trip.TryCommit(hop,client.TerritoryType,point.Id,fare))
            throw new InvalidOperationException($"未传送至{point.Name}。本段 {fare} 金币，预算余额 {trip.Limit-trip.Committed}。");
        job.InTransit=hop;
        job.Enter(GearStep.Travel,$"正在传送至{point.Name} · 本段 {fare} 金币",60);
        job.Next=now+500;
        if(!SendHop(hop,point))
        {
            job.InTransit=null;
            throw new InvalidOperationException("传送请求未被接受，不会重复发送。");
        }
    }

    private unsafe bool SendHop(TravelHop hop,TravelPoint point)=>
        hop.Local?pi.GetIpcSubscriber<uint,bool>("Lifestream.AethernetTeleportById").InvokeFunc(point.Id):
        hop.Via==GearTravel.Lifestream?pi.GetIpcSubscriber<uint,byte,bool>("Lifestream.Teleport").InvokeFunc(point.Id,0):
        Telepo.Instance()->Teleport(point.Id,0);

    private unsafe void PollHop(GearJob job,long now)
    {
        var hop=job.InTransit!;
        if(client.TerritoryType==hop.From)
        {
            job.ArrivedAt=0;
            if(Visible("SelectYesno"))job.Message="请核对游戏传送确认框，等待抵达"+hop.Point!.Name;
            return;
        }
        if(client.TerritoryType!=hop.To)throw new InvalidOperationException("落地地图与确认路线不符。");
        if(BlockingReason()!="" || AwaitingTeleport(hop.Via))
        {job.ArrivedAt=0;return;}
        if(job.ArrivedAt==0){job.ArrivedAt=now;return;}
        if(now-job.ArrivedAt<1200)return;
        job.ArrivedAt=0;job.InTransit=null;
        job.Enter(GearStep.Locate,"已抵达"+ZoneLabel(hop.To)+"，准备寻路",300);
    }
}
