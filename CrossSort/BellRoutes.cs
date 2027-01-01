using System.Numerics;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;

namespace CrossSort;

internal sealed record BellCity(uint Crystal,uint Zone,uint Shard=0,uint Market=0)
{
    internal uint BellZone=>Shard==0?Zone:Market;
    internal uint Landing=>Shard==0?Crystal:Shard;
}

internal sealed record BellChoice(BellCity City,uint Cost,float Meters)
{
    // One extra 10 m is worth saving 100 gil. This is a ranking weight, never a charge.
    internal float Score=>Cost+Meters*10;
}

internal static class BellRoutes
{
    // Split cities require an explicitly preferred, unlocked market shard.
    internal static readonly BellCity[] Cities=[
        new(8,129),new(2,132,26,133),new(9,130,125,131),new(70,418,84,419),
        new(24,156),new(75,478),new(104,635),new(111,628),new(133,819),new(134,820),
        new(182,962),new(183,963),new(216,1185),new(217,1186)
    ];

    private static Vector3[] Positions(string bg,string file,Func<string,LgbFile?> read,
        Func<LayerCommon.InstanceObject,bool> include)
    {
        int level=bg.IndexOf("/level/",StringComparison.Ordinal);
        if(level<=0 || read("bg/"+bg[..level]+"/level/"+file+".lgb") is not {} layout)return [];
        List<Vector3> result=[];
        foreach(var layer in layout.Layers)
        foreach(var obj in layer.InstanceObjects)
        {
            if(!include(obj))continue;
            var p=obj.Transform.Translation;
            if(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z))
                result.Add(new(p.X,p.Y,p.Z));
        }
        return result.ToArray();
    }

    internal static Vector3[] Bells(uint zone,string bg,Func<string,LgbFile?> read,Func<uint,bool> isBell)
    {
        string file=zone switch{819 or 820 or 962 or 963=>"planevent",1185=>"bg",_=>"planlive"};
        return Positions(bg,file,read,obj=>obj.Object is LayerCommon.EventInstanceObject e && isBell(e.ParentData.BaseId));
    }

    // Aetheryte.Level points at planmap PopRange instances, not the centre of the crystal.
    internal static float? Distance(Lumina.Excel.Sheets.Aetheryte node,string bg,Func<string,LgbFile?> read,Vector3[] bells)
    {
        HashSet<uint> ids=[];
        foreach(var level in node.Level)if(level.RowId!=0)ids.Add(level.RowId);
        var landings=Positions(bg,"planmap",read,obj=>obj.AssetType==LayerEntryType.PopRange && ids.Contains(obj.InstanceId));
        return MeanDistance(landings,bells);
    }

    internal static float? MeanDistance(Vector3[] landings,Vector3[] bells)=>
        landings.Length==0 || bells.Length==0?null:landings.Average(p=>bells.Min(b=>Vector3.Distance(p,b)));

    internal static IEnumerable<BellChoice> Choices(uint from,Options options,IReadOnlyDictionary<uint,uint> fares,
        Func<BellCity,float?> distance)
    {
        if(!options.TravelToBell || !options.WalkToBell || options.GearPath==GearNavigation.Manual ||
           options.LeveTravel==GearTravel.Manual || from==0)yield break;
        List<BellChoice> valid=[];
        foreach(var city in Cities.OrderByDescending(c=>c.Crystal==options.BellDestination))
        {
            if(city.BellZone==from || city.Shard!=0 && (city.Crystal!=options.BellDestination ||
               options.LeveTravel==GearTravel.Game))continue;
            uint cost=0;
            if(city.Zone!=from && !fares.TryGetValue(city.Crystal,out cost))continue;
            if(cost>Math.Clamp(options.TravelGilLimit,0,99999) ||
               distance(city) is not {} meters || !float.IsFinite(meters) || meters<0)continue;
            var choice=new BellChoice(city,cost,meters);
            if(city.Crystal==options.BellDestination){yield return choice;yield break;}
            valid.Add(choice);
        }
        foreach(var choice in valid.OrderBy(x=>x.Score).ThenBy(x=>x.Meters).ThenBy(x=>x.City.Crystal))yield return choice;
    }
}

internal enum BellLanding { Wait, Ready, Stop }

// Only a confirmed interaction or a submitted teleport can authorize a
// loading gap. A missing identity can never count as a successful arrival.
internal enum MapPresence { Invalid, Loading, Present }
internal readonly record struct PlannedTransfer(ulong Owner,uint From,uint To,long Deadline)
{
    internal MapPresence Check(long now,ulong player,uint zone,bool loading)
    {
        if(Owner==0 || now>=Deadline || player!=0 && player!=Owner ||
           zone!=0 && zone!=From && zone!=To)return MapPresence.Invalid;
        if(!loading && player!=0 && zone!=0)return MapPresence.Present;
        if(From==To || From==0 || To==0)return MapPresence.Invalid;
        // The ID can clear before BetweenAreas and repopulate after it.
        return MapPresence.Loading;
    }
}

internal sealed class BellTransit(ulong owner,TravelHop hop,long start,TravelHop? connection=null,uint? origin=null)
{
    internal PlannedTransfer Transfer {get;}=new(owner,hop.From,hop.To,start+60000);
    internal GearTravel Via=>hop.Via;
    internal uint Origin=>origin??hop.From;
    internal TravelHop? Connection=>connection;
    private long? settled;
    internal BellLanding Check(long now,ulong player,uint zone,bool loading,bool busy)
    {
        var presence=Transfer.Check(now,player,zone,loading);
        if(presence==MapPresence.Invalid)return BellLanding.Stop;
        if(zone!=hop.To || presence==MapPresence.Loading || busy){settled=null;return BellLanding.Wait;}
        settled??=now;
        return now-settled>=1200?BellLanding.Ready:BellLanding.Wait;
    }
}
