using CrossSort;
using Lumina.Data.Files;
using Lumina.Excel.Sheets;

internal static class BellRouteTests
{
    internal static void Run(Action<bool,string> test)
    {
        Options o=new();
        Dictionary<uint,uint> fares=new(){{8,100},{24,0},{75,55},{999,0}};
        test(!BellRoutes.Choices(134,o,fares,_=>50).Any(),"Bell travel requires opt-in");
        o.TravelToBell=true;
        test(BellRoutes.Choices(134,o,fares,_=>50).Select(x=>x.City.Crystal).SequenceEqual(new uint[]{24,75,8}) &&
            BellRoutes.Choices(156,o,fares,_=>50).First().City.Crystal==75,"Bell low fare first, exclude unverified and current maps");
        test(BellRoutes.MeanDistance([new(0,0,0),new(11,0,0)],[new(1,0,0),new(14,0,0)])==2 &&
            BellRoutes.MeanDistance([],[])==null,"Bell average nearest distance across all landing points");
        uint Best()=>BellRoutes.Choices(134,o,fares,c=>c.Crystal==8?20:70).First().City.Crystal;
        test(Best()==8,"Bell shorter walk beats lower fare");
        fares[8]=600;
        test(Best()==24,"Bell substantial savings offset distance");
        o.BellDestination=8;
        test(Best()==8,"Bell preferred city overrides score");
        o.TravelGilLimit=500;
        test(Best()==24 && o.BellDestination==8,"Bell budget fallback preserves preference");
        o.TravelGilLimit=3000;
        test(BellRoutes.Choices(134,o,fares,c=>c.Crystal==8?null:30).First().City.Crystal==24,
            "Bell unavailable map skips preferred destination");
        o.BellDestination=2;
        test(Best()==24,"Bell locked city falls back");
        fares[2]=150;
        test(Best()==2 && BellRoutes.Choices(132,o,fares,_=>30).First().Cost==0,
            "Bell market connection supports free local departure");
        o.LeveTravel=GearTravel.Game;
        test(Best()==24,"Bell native mode excludes Lifestream-only routes");
        o.BellDestination=0;o.LeveTravel=GearTravel.Auto;
        test(BellRoutes.Choices(134,o,fares,c=>c.Crystal==2?0:99).All(x=>x.City.Shard==0),
            "Bell automatic selection uses direct arrivals");
        o.LeveTravel=GearTravel.Manual;
        test(!BellRoutes.Choices(134,o,fares,_=>50).Any(),"Bell manual travel stays put");
        o.LeveTravel=GearTravel.Auto;o.GearPath=GearNavigation.Manual;
        test(!BellRoutes.Choices(134,o,fares,_=>50).Any(),"Bell manual walk stays put");
        o.GearPath=GearNavigation.Auto;o.WalkToBell=false;
        test(!BellRoutes.Choices(134,o,fares,_=>50).Any(),"Bell disabled approach stays put");
        o.WalkToBell=true;o.TravelGilLimit=0;
        var point=new TravelPoint(8,129,"test",default,100);
        var plan=GearJourney.Build(134,o,[(0,new GearDestination(0,"bell",129,default))],[point],true,false,false);
        var hop=plan.Hops.Single();
        test(!plan.TryCommit(hop,134,8,100) && plan.TryCommit(hop,134,8,0) &&
            !plan.TryCommit(hop,134,8,0),"Bell zero budget only permits one free hop");
        var travel=new BellTransit(12,hop,0);
        test(travel.Check(1,12,134,false,false)==BellLanding.Wait &&
            travel.Check(4000,12,0,true,true)==BellLanding.Wait &&
            travel.Check(8000,12,129,false,false)==BellLanding.Wait &&
            travel.Check(9000,12,129,false,true)==BellLanding.Wait &&
            travel.Check(10000,12,129,false,false)==BellLanding.Wait &&
            travel.Check(11200,12,129,false,false)==BellLanding.Ready,"Bell destination must settle after load");
        test(travel.Check(12000,13,129,false,false)==BellLanding.Stop &&
            travel.Check(13000,12,130,false,false)==BellLanding.Stop &&
            travel.Check(60000,12,134,false,true)==BellLanding.Stop,"Bell wrong owner, map and timeout stop");
        var loading=new BellTransit(12,hop,0);
        test(loading.Check(250,0,134,false,false)==BellLanding.Wait &&
            loading.Check(500,0,134,true,true)==BellLanding.Wait &&
            loading.Check(1200,0,0,true,true)==BellLanding.Wait &&
            loading.Check(2100,0,129,false,false)==BellLanding.Wait &&
            loading.Check(4000,12,129,false,false)==BellLanding.Wait &&
            loading.Check(5000,12,129,true,false)==BellLanding.Wait &&
            loading.Check(6500,12,129,false,false)==BellLanding.Wait &&
            loading.Check(7800,12,129,false,false)==BellLanding.Ready,
            "Bell transfer waits for original identity, local player and a fresh stable landing");
        test(loading.Check(9000,13,129,true,true)==BellLanding.Stop &&
            loading.Check(9500,0,130,true,true)==BellLanding.Stop &&
            loading.Check(60000,0,0,true,true)==BellLanding.Stop,
            "Loading never excuses a changed character, unrelated map or expired transfer");
        var plaza=new BellTransit(12,new(0,132,132,GearTravel.Manual,null),0);
        test(plaza.Check(1000,0,0,true,true)==BellLanding.Stop,
            "A local wait before a city connection is not an issued transfer");
        var shard=new TravelHop(1,132,133,GearTravel.Lifestream,new(26,133,"market",default,0),true);
        var relay=new BellTransit(12,shard,20000,origin:134);
        test(relay.Origin==134 && relay.Check(21000,12,132,false,false)==BellLanding.Wait &&
            relay.Check(23000,12,133,false,false)==BellLanding.Wait &&
            relay.Check(24500,12,133,false,false)==BellLanding.Ready &&
            relay.Check(26000,12,134,false,false)==BellLanding.Stop,"Bell connection binds only the final map");
        var tour=new RetainerTour(0,12,134,[]);
        tour.WaitForInitialList(true);
        tour.AllowApproach(55000,129);
        test(tour.Territory==129 && tour.Handoff(130000,false,false,false,false)==BellHandoff.Wait &&
            tour.Handoff(135000,true,true,false,false)==BellHandoff.Wait && !tour.BeforeFirstBell &&
            tour.Handoff(137000,true,true,false,false)==BellHandoff.Ready,"Bell handoff remains guarded after travel");
    }

    internal static void CheckMaps(Lumina.GameData game,Action<bool,string> test)
    {
        var areas=game.GetExcelSheet<TerritoryType>()!;
        var names=game.GetExcelSheet<EObjName>()!;
        var nodes=game.GetExcelSheet<Aetheryte>()!;
        System.Numerics.Vector3[] Bells(uint zone)=>BellRoutes.Bells(zone,areas.GetRow(zone).Bg.ToString(),p=>game.GetFile<LgbFile>(p),
            id=>names.GetRowOrDefault(id) is {} n && BellSession.IsBellName(n.Singular.ToString(),"传唤铃"));
        foreach(var city in BellRoutes.Cities)
        {
            var crystal=nodes.GetRow(city.Crystal);
            var landing=nodes.GetRow(city.Landing);
            var area=areas.GetRow(city.BellZone);
            var distance=BellRoutes.Distance(landing,area.Bg.ToString(),p=>game.GetFile<LgbFile>(p),Bells(city.BellZone));
            test(crystal.IsAetheryte && !crystal.Invisible && crystal.Territory.RowId==city.Zone &&
                landing.Territory.RowId==city.BellZone && (city.Shard==0 ||
                    !landing.IsAetheryte && landing.AethernetGroup!=0 && landing.AethernetGroup==crystal.AethernetGroup) &&
                distance is >0 and <300,$"Bell CN {city.Crystal} → {city.Landing} · {distance:F1} m");
        }
        test(Bells(134).Length==0 && Bells(131).Length>0 && Bells(133).Length>0,"Bell CN outdoor vs same-map market");
    }
}
