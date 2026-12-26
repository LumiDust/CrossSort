using CrossSort;
using System.Numerics;

internal static class TravelTests
{
    internal static void Run(Action<bool,string> test)
    {
        GearDestination City(uint id)=>new(id,"npc",id,new Vector3(12,0,-2));
        var old=new TravelPoint(182,962,"旧萨雷安",Vector2.Zero,650);
        var tul=new TravelPoint(216,1185,"图莱尤拉",Vector2.Zero,980);
        var deck=new TravelPoint(8,129,"利姆萨·罗敏萨下层甲板",Vector2.Zero,590);
        var options=new Options {TravelGilLimit=1500};
        TravelPoint[] points=[old,tul,deck];
        (int,GearDestination)[] route=[(0,City(962)),(1,City(962)),(2,City(1185)),(3,City(1185))];
        var trip=GearJourney.Build(132,options,route,points,true,true,true);
        var first=trip.Hops[0];var next=trip.Hops[1];
        test(trip.Hops.Length==2 && first is {Stage:0,Point.Id:182,Via:GearTravel.Lifestream} &&
             next is {Stage:2,From:962,Point.Id:216} && trip.Next(1,962)==null,
             "travel combines same-zone steps and prefers Lifestream");
        test(trip.Current(132,options) && !trip.Current(129,options) &&
             !trip.Current(132,new Options{TravelGilLimit=1400}),"travel review bound to settings and origin");
        test(!trip.TryCommit(first,132,216,650) && !trip.TryCommit(first,129,182,650) &&
             !trip.TryCommit(first with{To=128},132,182,650) && trip.Committed==0,
             "travel refuses wrong destination, origin or altered plan");
        test(trip.TryCommit(first,132,182,620) && !trip.TryCommit(first,132,182,620) &&
             trip.Next(0,132)==null && trip.Committed==620,
             "travel reserves live quote only once even before arrival");
        test(!trip.TryCommit(next,962,216,881) && trip.Committed==620 &&
             trip.TryCommit(next,962,216,880) && trip.Committed==1500,
             "travel refuses repriced hop above remaining budget");
        var native=GearJourney.Build(962,options,route,points,false,false,false);
        test(native.Hops is [{Via:GearTravel.Game,To:1185}],"travel uses native only in automatic or explicit game mode");
        var manual=GearJourney.Build(132,new Options{LeveTravel=GearTravel.Lifestream},route,points,false,false,false);
        test(manual.Hops.All(h=>h.Via==GearTravel.Manual) &&
             !manual.TryCommit(manual.Hops[0],132,182,0),"travel missing selected provider never silently switches");
        var limited=GearJourney.Build(132,new Options{TravelGilLimit=0},route,[old],true,true,true);
        test(!limited.TryCommit(limited.Hops[0],132,182,1) && limited.TryCommit(limited.Hops[0],132,182,0) &&
             limited.Hops[1].Via==GearTravel.Manual,"travel zero limit allows free travel and locked points stay manual");
        var near=GearJourney.Build(132,options,[(1,City(138))],
            [new(13,138,"east",new(650,513),10),new(14,138,"west",new(260,218),30)],true,false,false);
        test(near.Hops.Single().Point?.Id==14,"travel chooses nearest unlocked crystal on target map");
        var limsa=GearJourney.Build(962,options,[(0,City(128)),(1,City(129))],points,true,true,true);
        test(limsa.Hops is [{To:129,Point.Id:8,Local:false},{To:128,Point.Id:41,Local:true},
            {To:129,Point.Id:8,Local:true}] && !limsa.TryCommit(limsa.Hops[1],129,41,1),
            "travel Limsa decks route uses local network without adding a fee");
        test(GearJourney.Build(962,options,[(0,City(128))],points,true,true,false).Hops is
            [{Via:GearTravel.Manual,To:128}],"travel missing Limsa shard does not charge a partial trip");
    }
}
