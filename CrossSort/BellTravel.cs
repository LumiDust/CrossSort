using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Lumina.Data.Files;
using Lumina.Excel.Sheets;
using Telepo=FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo;
using State=FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly Dictionary<uint,Vector3[]> bellMaps=[];
    private readonly Dictionary<uint,float?> bellDistances=[];
    private Vector3? bellWaypoint;
    private BellTransit? bellTransit;
    private bool bellNoLocal,bellExtended;
    private long bellLookupAfter;
    private string bellTravelHint="";

    private void BellDestinationSettings()
    {
        var nodes=data.GetExcelSheet<Aetheryte>();
        const string auto="自动（距离与费用）";
        string Label(BellCity city)=>nodes.GetRowOrDefault(city.Crystal)?.PlaceName.Value.Name.ToString()??"未知地点";
        var current=BellRoutes.Cities.FirstOrDefault(c=>c.Crystal==settings.BellDestination);
        ImGui.SetNextItemWidth(208*Scale);
        if(!ImGui.BeginCombo("##bellCity",current==null?auto:Label(current)))return;
        if(ImGui.Selectable(auto,current==null)){settings.BellDestination=0;SavePreferences();}
        if(ImGui.IsItemHovered())ImGui.SetTooltip("只比较已解锁且未超预算的直达点。平均直线距离每少 10 米，相当于节约 100 金币。");
        foreach(var city in BellRoutes.Cities)
        {
            var suffix=city.Shard==0?"":" · 城内换乘";
            if(ImGui.Selectable(Label(city)+suffix,current==city)){settings.BellDestination=city.Crystal;SavePreferences();}
            if(city.Shard!=0 && ImGui.IsItemHovered())
                ImGui.SetTooltip("需选择自动或 Lifestream 传送，并解锁当地市场的都市传送网。");
        }
        ImGui.EndCombo();
    }

    private void ClearBellRoute()
    {
        bellWaypoint=null;bellTransit=null;bellNoLocal=bellExtended=false;
        bellLookupAfter=0;bellTravelHint="";
    }

    private void ExtendBellApproach(long now,uint zone)
    {
        if(bellExtended || tour is {BeforeFirstBell:false})return;
        bellExtended=true;
        bellSession.AllowApproach(now);
        tour?.AllowApproach(now,zone);
    }

    private Vector3[] MapBells(TerritoryType area)
    {
        if(bellMaps.TryGetValue(area.RowId,out var spots))return spots;
        var labels=data.GetExcelSheet<EObjName>();
        return bellMaps[area.RowId]=BellRoutes.Bells(area.RowId,area.Bg.ToString(),path=>data.GetFile<LgbFile>(path),
            id=>labels.GetRowOrDefault(id) is {} row && BellSession.IsBellName(row.Singular.ToString(),localBellName??""));
    }

    private unsafe float? BellDistance(BellCity city,bool life)
    {
        var nodes=data.GetExcelSheet<Aetheryte>();
        if(nodes.GetRowOrDefault(city.Crystal) is not {IsAetheryte:true,Invisible:false} main ||
           main.Territory.RowId!=city.Zone || nodes.GetRowOrDefault(city.Landing) is not {} node ||
           node.Territory.RowId!=city.BellZone)return null;
        if(city.Shard!=0 && (!life || !LifeNetworkReady() || State.Instance()==null ||
           !State.Instance()->IsAetheryteUnlocked(city.Shard) || node.AethernetGroup==0 ||
           node.AethernetGroup!=main.AethernetGroup))return null;
        if(bellDistances.TryGetValue(city.Landing,out var cached))return cached;
        try
        {
            var area=data.GetExcelSheet<TerritoryType>().GetRow(city.BellZone);
            return bellDistances[city.Landing]=BellRoutes.Distance(node,area.Bg.ToString(),
                path=>data.GetFile<LgbFile>(path),MapBells(area));
        }
        catch(Exception ex)
        {
            log.Warning(ex,$"CrossSort 无法核对地图 {city.BellZone} 的落点，跳过此路线。");
            return bellDistances[city.Landing]=null;
        }
    }

    private void SeekBell(long now,uint zone,Vector3 origin)
    {
        if(condition.Any(ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56,ConditionFlag.BoundByDuty95) ||
           data.GetExcelSheet<TerritoryType>().GetRowOrDefault(zone) is not {} area ||
           area.ContentFinderCondition.RowId!=0 || area.TerritoryIntendedUse.RowId>1)return;
        try
        {
            if(!bellNoLocal && bellWaypoint==null)
            {
                var positions=MapBells(area);
                if(positions.Length>0)bellWaypoint=positions.MinBy(p=>Vector3.DistanceSquared(p,origin));
                else
                {
                    // Give nearby dynamic objects time to load before paying for a trip.
                    bellNoLocal=true;bellLookupAfter=now+1500;
                    bellTravelHint="正在确认附近是否有雇员铃…";
                }
            }
            if(bellWaypoint is {} at)
            {
                float distance=Vector3.Distance(origin,at);
                if(distance<6)
                {
                    StopBellWalk();
                    bellSession.Walking("已到地图标记附近，等待实际雇员铃加载。");return;
                }
                ExtendBellApproach(now,zone);
                ApproachGear(bellWalk,at,"雇员铃附近");
                bellSession.Walking($"{bellWalk.Message} · 约 {distance:F0} 米");return;
            }
            if(!settings.TravelToBell || settings.LeveTravel==GearTravel.Manual)
            {
                bellSession.Walking(!settings.TravelToBell?"本地图未找到雇员铃，跨图找铃未开启。":"本地图未找到雇员铃，当前设置为自行跨图。");
                return;
            }
            if(now>=bellLookupAfter)
            {
                bellLookupAfter=now+2000;
                bellTravelHint=FindBellTrip(now,zone);
            }
            bellSession.Walking(bellTravelHint);
        }
        catch(Exception ex)
        {
            StopBell(ex is InvalidOperationException?ex.Message:"无法核对雇员铃路线，已停止。");
            log.Warning(ex,"CrossSort 查找雇员铃路线失败");
        }
    }

    private unsafe string FindBellTrip(long now,uint zone)
    {
        // Never change a previously approved gear itinerary, a roster handoff
        // or the map of an in-flight inventory operation.
        if(gearPickup!=null || tour is {BeforeFirstBell:false} ||
           run is {TotalConfirmed:>0} or {Pending:not null} or {Recovering:true})
            return "本批已有固定路线或操作记录，请在当前地图靠近雇员铃。";
        if(AvailablePath()==GearNavigation.Manual)return "等待寻路插件就绪，尚未传送。";
        if(LifeBusy() || Telepo.Instance()==null || Telepo.Instance()->ActiveTeleportRequest ||
           NavigationBusy())
            return "等待其他传送或寻路任务结束。";
        if(InventoryConflict() is {Length:>0} conflict)return conflict;
        bool life=LifeTravelReady();
        if(settings.LeveTravel==GearTravel.Lifestream && !life)return "Lifestream 不可用，未传送。";
        var crystals=data.GetExcelSheet<Aetheryte>();
        // Limit first-time layout parsing to one destination per poll. Never
        // rank partial results against the remaining, not-yet-read maps.
        int cachedCount=bellDistances.Count;
        bool pending=false;
        float? Estimate(BellCity city)
        {
            if(bellDistances.Count!=cachedCount && !bellDistances.ContainsKey(city.Landing))
            {
                pending=true;return null;
            }
            return BellDistance(city,life);
        }
        var choice=BellRoutes.Choices(zone,settings,TravelFares(),Estimate).FirstOrDefault();
        if(pending)
        {
            bellLookupAfter=now+150;
            return "正在比较可用目的地的传送费和落地距离…";
        }
        if(choice==null)return $"没有预算内可用的找铃路线（上限 {settings.TravelGilLimit:N0} 金币）。";
        var target=choice.City;
        var id=target.Crystal;
        var to=target.Zone;
        string name=crystals.GetRow(id).PlaceName.Value.Name.ToString();
        string mode=settings.BellDestination==id?"首选":settings.BellDestination==0?"自动":"首选不可用，自动改选";
        string detail=$"{mode} · {name} · {choice.Cost:N0} 金币 · {(target.Shard!=0?"换乘后":"落地后")}约 {choice.Meters:F0} 米";
        TravelHop? connection=target.Shard==0?null:new(1,to,target.Market,GearTravel.Lifestream,
            new(target.Shard,target.Market,"市场",default,0),true);
        if(zone==to && connection!=null)
        {
            // Already in the main plaza's zone. Only the free shard is needed.
            bellTransit=new(character,new(0,zone,zone,GearTravel.Manual,null),now,connection);
        }
        else
        {
            var point=new TravelPoint(id,to,name,default,choice.Cost);
            var trip=GearJourney.Build(zone,settings,[(0,new GearDestination(0,"雇员铃",to,default))],
                [point],life,false,false);
            if(trip.Hops is not [{Paid:true} hop])return "传送方式不可用。";
            if(hop.Via==GearTravel.Lifestream && PartnerFlag("Lifestream.IsBusy")!=false)
                return "等待 Lifestream 空闲。";
            if(!TravelFares().TryGetValue(id,out var fare) || fare!=choice.Cost || !trip.TryCommit(hop,zone,id,fare))
                return "传送报价已变化，正在重新核对。";
            if(!SendHop(hop,point))throw new InvalidOperationException("找铃传送未被接受，已停止，未重发。");
            bellTransit=new(character,hop,now,connection);
        }
        log.Information($"CrossSort 跨图找铃 · {zone} → {target.BellZone} · {detail}");
        return detail;
    }

    private unsafe void PollBellTravel(BellTransit trip,long now)
    {
        var zone=client.TerritoryType;
        ulong who=player.ContentId;
        bool loading=MapLoading();
        if(!bellSession.Searching || !client.IsLoggedIn || character!=trip.Transfer.Owner || condition.Any(ConditionFlag.LoggingOut,
           ConditionFlag.InCombat,ConditionFlag.Unconscious,ConditionFlag.TradeOpen) || !settings.TravelToBell ||
           !settings.WalkToBell || settings.GearPath==GearNavigation.Manual || settings.LeveTravel==GearTravel.Manual)
        {StopBell("角色状态或设置发生变化，已停止跨图找铃。");return;}
        if(bellWalk.Following || bellWalk.Endpoint.Stopped)
        {
            if(loading || zone!=bellWalk.WalkZone || who!=character || now>=trip.Transfer.Deadline)
            {StopBell("前往都市传送网超时或角色、地图已改变。");return;}
            if(now<nextBellPoll)return;
            try
            {
                if(PollWalk(bellWalk,now))
                {nextBellPoll=now+200;bellSession.Walking(bellWalk.Message);return;}
            }
            catch(InvalidOperationException ex){StopBell(ex.Message);return;}
        }
        bool busy=loading || who==0 || zone==0 || BlockingReason()!="" || AwaitingTeleport(trip.Via);
        switch(trip.Check(now,who,zone,loading,busy))
        {
            case BellLanding.Wait:
                if(!loading && who!=0 && zone!=0 && Visible("SelectYesno"))bellSession.Walking("请核对游戏中的传送确认框。");
                return;
            case BellLanding.Stop:
                StopBell("找铃传送超时或抵达地图不符，已停止，未重复传送。");return;
        }
        // Only the confirmed landing may rebind a pre-visit operation.
        // Subsequent territory changes still use the normal abort guards.
        var from=trip.Origin;
        if(tour!=null && (!tour.BeforeFirstBell || tour.Territory!=from || tour.Character!=character) ||
           run!=null && run.Zone!=from || pendingNote!=null && pendingNote.Zone!=from ||
           production!=null && production.Zone!=from || native!=null && native.Zone!=from)
        {StopBell("原任务已变化，已停止找铃。");return;}
        if(trip.Connection is {} local)
        {
            if(now<nextBellPoll)return;
            nextBellPoll=now+200;
            if(zone!=local.From || settings.LeveTravel==GearTravel.Game ||
               PartnerFlag("Lifestream.IsBusy")!=false || InventoryConflict()!="")
            {StopBell("城内换乘条件已改变，已停止。");return;}
            if(!AtCityCrystal(bellWalk,local))
            {bellSession.Walking("前往市场 · "+bellWalk.Message);return;}
            if(NavigationBusy() ||
               !SendHop(local,local.Point!))
            {StopBell("城内换乘未启动，已停止，未重发。");return;}
            bellSession.Walking("正在经都市传送网前往市场…");
            bellTransit=new(character,local,now,origin:from);
            return;
        }
        if(run!=null)run.Zone=zone;
        if(pendingNote!=null)pendingNote=pendingNote with{Zone=zone};
        if(production!=null)production.Zone=zone;
        if(native!=null)native.Zone=zone;
        StopBell();StartBell();
        ExtendBellApproach(now,zone);
        log.Information($"CrossSort 跨图找铃已抵达 {zone}，继续核对雇员铃。");
    }
}
