using System.Numerics;

namespace CrossSort;

public enum GearTravel { Auto, Lifestream, Game, Manual }

public sealed partial class Options
{
    public GearTravel LeveTravel {get;set;}
    public int TravelGilLimit {get;set;}=3000;
}

internal sealed record TravelPoint(uint Id,uint Zone,string Name,Vector2 Position,uint Cost);
internal sealed record TravelHop(int Stage,uint From,uint To,GearTravel Via,TravelPoint? Point,bool Local=false)
{
    internal bool Paid=>Via!=GearTravel.Manual && !Local;
}

// Freeze the destination, provider and total fee authorization at review time.
// Re-price individual hops from their actual departure zone just before sending.
internal sealed class GearJourney(uint start,GearTravel mode,int limit,TravelHop[] hops)
{
    internal readonly TravelHop[] Hops=hops;
    internal readonly int Limit=limit;
    internal int Committed {get;private set;}
    private readonly HashSet<TravelHop> issued=[];
    internal bool Current(uint zone,Options options)=>zone==start && options.LeveTravel==mode &&
        Math.Clamp(options.TravelGilLimit,0,99999)==Limit;

    internal static GearJourney Build(uint origin,Options options,IEnumerable<(int Stage,GearDestination Destination)> stops,
        IReadOnlyList<TravelPoint> points,bool life,bool network,bool upperShard)
    {
        var mode=options.LeveTravel;
        var provider=mode switch
        {
            GearTravel.Auto or GearTravel.Lifestream when life=>GearTravel.Lifestream,
            GearTravel.Auto or GearTravel.Game=>GearTravel.Game,
            _=>GearTravel.Manual
        };
        var zone=origin;
        List<TravelHop> result=[];
        foreach(var (stage,dest) in stops)
        {
            if(dest.Territory==zone)continue;
            bool local=network && provider==GearTravel.Lifestream;
            void Add(uint to,GearTravel via,TravelPoint? spot=null,bool shard=false)
            {
                result.Add(new(stage,zone,to,via,spot,shard));
                zone=to;
            }
            // Limsa's upper decks have no main aetheryte. The issuing NPC
            // and the tradecraft recipient are on opposite decks.
            if(dest.Territory==128)
            {
                if(local && upperShard && (zone==129 || points.Any(p=>p.Id==8 && p.Zone==129)))
                {
                    if(zone!=129)Add(129,provider,points.First(p=>p.Id==8 && p.Zone==129));
                    Add(128,provider,new(41,128,"冒险者行会前",default,0),true);
                }
                else Add(128,GearTravel.Manual);
                continue;
            }
            if(zone==128 && dest.Territory==129 && local && points.Any(p=>p.Id==8 && p.Zone==129))
            {
                Add(129,provider,new(8,129,"以太之光广场",default,0),true);
                continue;
            }
            var at=new Vector2(dest.Position.X,dest.Position.Z);
            var point=points.Where(p=>p.Zone==dest.Territory).OrderBy(p=>Vector2.DistanceSquared(at,p.Position))
                .ThenBy(p=>p.Cost).FirstOrDefault();
            if(provider==GearTravel.Manual || point==null)Add(dest.Territory,GearTravel.Manual);
            else Add(dest.Territory,provider,point);
        }
        return new(origin,mode,Math.Clamp(options.TravelGilLimit,0,99999),result.ToArray());
    }

    internal TravelHop? Next(int stage,uint zone)=>Hops.FirstOrDefault(h=>h.Stage==stage && h.From==zone && !issued.Contains(h));

    internal bool TryCommit(TravelHop hop,uint zone,uint id,uint fare)
    {
        if(hop.From!=zone || hop.Point?.Id!=id || hop.Via==GearTravel.Manual ||
           !Hops.Contains(hop) || fare>Limit-Committed || hop.Local && fare!=0 || !issued.Add(hop))return false;
        Committed+=(int)fare;
        return true;
    }
}
