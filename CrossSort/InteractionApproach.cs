using System.Numerics;

namespace CrossSort;

internal sealed class InteractionApproach
{
    // Navigation can end at the closest mesh point. Only the real object can
    // authorize interaction. Use 3D distance to reject a different floor.
    internal const float StopRadius=1.5f;
    // A moving character should approach closely. At rest the collidable
    // cabinet's centre may still be farther away than the path endpoint.
    internal static bool InReach(float distance,bool nativeRange,bool following=false)=>
        nativeRange && distance>=0 && distance<=(following?2.25f:3f);

    private long since;
    private ulong target;
    private Vector3 anchor;

    internal void Reset()=>target=0;
    internal bool Settled(ulong id,Vector3 position,long now)
    {
        if(id==0 || target!=id || !float.IsFinite(Vector3.DistanceSquared(position,anchor)) ||
            Vector3.DistanceSquared(position,anchor)>0.01f || now<since)
        {
            since=now;target=id;anchor=position;return false;
        }
        return now-since>=350;
    }
}

// A valid event range alone does not guarantee a usable standing spot.
// Stay on this side of the bell and on the player's floor, never walk to its centre.
internal static class BellStance
{
    internal const float ApproachRadius=1.85f;
    internal const float StepRadius=0.16f;
    internal static IEnumerable<Vector3> Options(Vector3 player,Vector3 bell)
    {
        var offset=player-bell;
        if(!(MathF.Abs(offset.Y)<1.5f))yield break;
        offset.Y=0;
        if(offset.Length() is not (>=0.85f and <=3f))yield break;
        var away=Vector3.Normalize(offset);
        var side=new Vector3(-away.Z,0,away.X)*0.76f;
        var middle=player-offset+away*1.72f;
        yield return middle+side;
        yield return middle-side;
        yield return player+away*0.65f;
    }

    internal static bool Safe(Vector3 player,Vector3 bell,Vector3 proposed,Vector3 point)=>
        Vector3.Distance(point,proposed)<=0.32f && MathF.Abs(point.Y-player.Y)<=0.25f &&
        Vector3.Distance(player,point) is >=0.5f and <=1.25f &&
        Vector3.Distance(bell,point) is >=1.45f and <=2.55f;

    internal static bool ShortPath(Vector3 from,Vector3 to,IReadOnlyList<Vector3> points)
    {
        var last=from;
        float length=0;
        foreach(var point in points)
        {
            if(MathF.Abs(point.Y-from.Y)>0.25f)return false;
            length+=Vector3.Distance(last,point);
            last=point;
        }
        return points.Count>0 && Vector3.Distance(last,to)<=0.2f && length<=Vector3.Distance(from,to)+0.25f;
    }
}

// A clerk's event position may be behind a counter. Approach a walkable
// spot on this floor, but leave permission to interact to the live NPC.
internal sealed class InnApproach
{
    internal const int Limit=3;
    internal const float Radius=0.22f;
    private readonly List<Vector3> attempted=[];
    private Vector3? blockedAt;
    internal int Attempts=>attempted.Count;
    internal Vector3? Last=>attempted.Count==0?null:attempted[^1];
    internal void Reset(){attempted.Clear();blockedAt=null;}

    internal bool Paused(Vector3 from)
    {
        if(blockedAt is not {} at)return false;
        if(attempted.Count>=Limit || Vector3.DistanceSquared(at,from)<2.25f)return true;
        // The player may have stepped off an isolated patch of ground.
        blockedAt=null;
        return false;
    }

    private static IEnumerable<Vector3> Candidates(InnStop inn,Vector3 center,Vector3 player,bool live)
    {
        // New Gridania, outside the counter at the Carline Canopy. The
        // map marker (24,-8,100) is almost exactly on the clerk himself.
        bool gridania=inn.Npc==1000102;
        if(gridania)yield return new(25.66f,-8f,99.74f);
        else if(!live)yield return center;
        var offset=player-center;
        float angle=gridania?0:MathF.Atan2(offset.Z,offset.X);
        for(int i=0;i<8;i++)
        {
            float a=angle+(i%2==0?-i/2:(i+1)/2)*MathF.PI/4;
            yield return center+new Vector3(MathF.Cos(a),0,MathF.Sin(a))*1.9f;
        }
    }

    internal Vector3? Pick(InnStop inn,Vector3 player,Vector3 target,bool live,
        Func<Vector3,Vector3?>? project,Func<Vector3,Vector3,bool>? connected)
    {
        if(Paused(player))return null;
        if(attempted.Count<Limit)
        {
            foreach(var candidate in Candidates(inn,target,player,live))
            {
                Vector3? projected=project==null?candidate:project(candidate);
                if(projected is not {} point || !(Vector3.Distance(point,candidate)<=0.85f) ||
                    MathF.Abs(point.Y-target.Y)>0.8f || Vector3.Distance(point,target)>2.65f ||
                    (live || inn.Npc==1000102) && Vector3.Distance(point,target)<1.05f ||
                    Vector3.DistanceSquared(point,player)<0.16f ||
                    attempted.Any(p=>Vector3.DistanceSquared(p,point)<0.64f))continue;
                if(connected!=null && !connected(player,point))continue;
                attempted.Add(point);
                return point;
            }
        }
        blockedAt=player;
        return null;
    }
}

internal enum EndpointAction { Recheck, StepCloser, Replan, WaitNearby, Failed }

internal sealed class PathEndpoint
{
    private long? stoppedAt;
    private bool adjusted,providerFailed;
    internal bool Stopped=>stoppedAt.HasValue;
    internal bool Waiting {get;private set;}
    internal const float CloseRadius=0.5f;

    internal void Reset(){Moving();adjusted=Waiting=false;}
    internal void Moving(){stoppedAt=null;providerFailed=false;}
    internal void Finished(long now,bool failed){stoppedAt??=now;providerFailed=failed;}

    // A navigation provider can report idle before the final player position
    // and event range have updated. Only retry movement, never an interaction.
    internal EndpointAction Observe(long now,float distance,bool realTarget)
    {
        stoppedAt??=now;
        if(now-stoppedAt.Value<900)return EndpointAction.Recheck;
        if(!float.IsFinite(distance) || distance<0)return EndpointAction.Failed;
        // One correction per leg. Never infer a failed plan from distance
        // alone: a legacy provider becoming idle can also mean manual cancel.
        if(providerFailed && !adjusted && distance>3.6f)
        {
            adjusted=true;stoppedAt=null;
            return EndpointAction.Replan;
        }
        if(!realTarget || distance>3.6f)return EndpointAction.Failed;
        if(!adjusted && distance>InteractionApproach.StopRadius)
        {
            adjusted=true;stoppedAt=null;
            return EndpointAction.StepCloser;
        }
        Waiting=true;
        return EndpointAction.WaitNearby;
    }
}
