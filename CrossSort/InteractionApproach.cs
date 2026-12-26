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
