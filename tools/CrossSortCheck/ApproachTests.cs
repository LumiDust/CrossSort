using System.Numerics;
using CrossSort;

internal static class ApproachTests
{
    internal static void Run(Action<bool,string> test)
    {
        test(!InteractionApproach.InReach(4.2f,true),"approach cabinet does not stop early on a positive range flag");
        test(InteractionApproach.InReach(1.6f,true) && !InteractionApproach.InReach(1.6f,false) &&
             !InteractionApproach.InReach(float.NaN,true),"approach checks both real distance and native range");
        test(InteractionApproach.InReach(2.26f,true) && !InteractionApproach.InReach(2.26f,false),
            "approach cabinet at recorded 2.26m honors native permission after Navex ends");
        var end=new PathEndpoint();
        test(!InteractionApproach.InReach(3.45f,true) &&
            !InteractionApproach.InReach(2.26f,true,true) &&
            end.Observe(488,2.26f,true)==EndpointAction.Recheck &&
            InteractionApproach.InReach(2.26f,true,!end.Stopped),
            "approach 3.45m to 2.26m rechecks after the route stops without aborting");
        test(end.Observe(750,2.26f,true)==EndpointAction.Recheck &&
            end.Observe(1400,2.26f,true)==EndpointAction.StepCloser &&
            end.Observe(1610,2.26f,true)==EndpointAction.Recheck &&
            end.Observe(2550,2.26f,true)==EndpointAction.WaitNearby &&
            end.Observe(4000,2.26f,true)==EndpointAction.WaitNearby && end.Waiting,
            "approach delayed range allows only one closer path and no interaction");
        end.Reset();
        test(!end.Stopped && !end.Waiting && end.Observe(200,2.26f,true)==EndpointAction.Recheck,
            "approach endpoint state clears between targets");
        end.Moving();
        test(end.Observe(1200,2.26f,true)==EndpointAction.Recheck &&
            end.Observe(2200,2.26f,false)==EndpointAction.Failed &&
            end.Observe(2400,4.2f,true)==EndpointAction.Failed,
            "approach resumed path restarts grace and never nudges at a marker or remote target");
        var arrival=new InteractionApproach();
        test(!arrival.Settled(77,Vector3.Zero,100) && !arrival.Settled(77,Vector3.UnitX,500) &&
            !arrival.Settled(77,Vector3.UnitX,749) && arrival.Settled(77,Vector3.UnitX,901),
            "approach wait for movement to stop");
        test(!arrival.Settled(78,Vector3.UnitX,1100) && !arrival.Settled(0,Vector3.UnitX,1600),
            "approach does not reuse a settled position for another target");
        var bell=new BellSession();
        BellCandidate[] far=[new(0,1,false,true),new(1,6,true,false),new(2,4,true,InteractionApproach.InReach(4,true))];
        test(bell.Step(50,1,7,false,"",far)==-1 && bell.ApproachIndex<0,"bell path passive scan cannot start a route");
        bell.Start(100,1,7);
        test(bell.Step(150,1,7,false,"",far)==-1 && bell.ApproachIndex==2,
            "bell path choose closest targetable bell and do not interact at four meters");
        arrival.Reset();
        BellCandidate[] near=[new(2,1.8f,true,true)];
        int At(long now)=>bell.Step(now,1,7,false,"",near,_=>arrival.Settled(42,Vector3.Zero,now));
        test(At(350)==-1 && bell.ApproachIndex<0 && At(550)==-1 && At(750)==2 && At(950)==-1,
            "bell path stop, settle and dispatch exactly one interaction");
        foreach(string reason in new[]{"zone","owner","busy","timeout","cancel","no bell"})
        {
            var session=new BellSession();
            session.Start(100,1,7);
            session.Step(150,1,7,false,"",far);
            if(reason=="cancel")session.Stop();
            int result=session.Step(reason=="timeout"?45200:300,reason=="owner"?2ul:1ul,reason=="zone"?8u:7u,
                false,reason=="busy"?"busy":"",reason=="no bell"?[]:far);
            test(result<0 && session.ApproachIndex<0,"bell path cancels on "+reason);
        }
    }
}
