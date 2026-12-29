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

internal enum EndpointAction { Recheck, StepCloser, WaitNearby, Failed }

internal sealed class PathEndpoint
{
    private long? stoppedAt;
    private bool adjusted;
    internal bool Stopped=>stoppedAt.HasValue;
    internal bool Waiting {get;private set;}
    internal const float CloseRadius=0.5f;

    internal void Reset(){stoppedAt=null;adjusted=Waiting=false;}
    internal void Moving()=>stoppedAt=null;

    // A navigation provider can report idle before the final player position
    // and event range have updated. Only retry movement, never an interaction.
    internal EndpointAction Observe(long now,float distance,bool realTarget)
    {
        stoppedAt??=now;
        if(now-stoppedAt.Value<900)return EndpointAction.Recheck;
        if(!realTarget || !float.IsFinite(distance) || distance<0 || distance>3.6f)return EndpointAction.Failed;
        if(!adjusted && distance>InteractionApproach.StopRadius)
        {
            adjusted=true;stoppedAt=null;
            return EndpointAction.StepCloser;
        }
        Waiting=true;
        return EndpointAction.WaitNearby;
    }
}
