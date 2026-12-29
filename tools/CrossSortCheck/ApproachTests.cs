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
        // Replay the measured 137 -> 129 arrival. Never repeat the paid hop, only the
        // initial interaction if no actual list or other UI has ever appeared.
        var tour=new RetainerTour(0,9,137,[]);
        tour.WaitForInitialList(true);
        tour.AllowApproach(8000,129);
        BellCandidate[] recorded=[new(2,1.80f,true,true,true,77)];
        BellSession Approach()
        {
            var s=new BellSession();
            s.Start(8000,9,129);
            s.Step(8100,9,129,false,"",[new(0,55.28f,true,false)]);
            if(s.Step(17628,9,129,false,"",recorded)!=2)throw new Exception("Bell trace failed before opening");
            return s;
        }
        var stuck=new BellSession();
        BellCandidate[] atBell=[new(2,1.50f,true,true,true,77)];
        stuck.Start(0,9,129);
        test(stuck.Step(100,9,129,false,"",atBell)==2 &&
             stuck.Step(5132,9,129,false,"",[],recover:true)==-1 &&
             stuck.Step(5780,9,129,false,"",atBell,_=>true)==-1 && stuck.Searching,
             "Bell 1.50m unanswered interaction must not repeat in the same position");
        int adjustments=0;
        BellCandidate[] moved=[new(2,1.86f,true,true,true,77,new(0.36f,0,0))];
        test(stuck.Step(6000,9,129,false,"",moved,_=>false,stepAside:_=>adjustments++)==-1 &&
             stuck.Step(6400,9,129,false,"",moved,_=>true,stepAside:_=>adjustments++)==2 &&
             stuck.Step(6836,9,129,true,"",[])==-1 && stuck.Phase==BellPhase.Engaged && adjustments==0,
             "Bell manual step 1.50m to 1.86m then real list in 436ms, no extra movement");
        var rejected=Approach();
        test(!rejected.PositionError(17700,"当前位置无法降落。") &&
             rejected.PositionError(17700,"当前位置无法进行该操作。") &&
             !rejected.PositionError(17900,"当前位置无法进行该操作。") &&
             rejected.Step(18300,9,129,false,"",[],recover:true)==-1 && !rejected.Searching &&
             rejected.Step(18500,9,129,false,"",[],recover:true)==-1 && rejected.Searching,
             "Bell only the specific position error shortens list wait, duplicate notification ignored");
        int Retry(long now,Vector3 pos,bool idle=true)=>rejected.Step(now,9,129,false,"",
            [recorded[0] with {PlayerPosition=pos}],_=>idle,stepAside:_=>adjustments++);
        test(Retry(18800,Vector3.Zero,false)==-1 && adjustments==0 &&
             Retry(19200,Vector3.Zero)==-1 && Retry(19400,Vector3.Zero)==-1 &&
             Retry(19600,new(0.04f,0,0))==-1 && Retry(19800,Vector3.UnitY)==-1 && adjustments==1 &&
             Retry(20000,new(0.1f,0,0.7f),false)==-1 && Retry(20400,new(0.1f,0,0.7f))==2 &&
             rejected.PositionError(20500,"当前位置无法进行该操作。") &&
             rejected.Step(21400,9,129,false,"",[],recover:true)==-1 && !rejected.Pending && adjustments==1,
             "Bell one sideways step works at unchanged bell distance, no jitter, vertical or third attempt");
        var late=Approach();
        late.PositionError(17700,"当前位置无法进行该操作。");
        late.Step(18500,9,129,false,"",[],recover:true);
        test(late.Step(18700,9,129,true,"",recorded,stepAside:_=>adjustments++)==-1 &&
             late.Phase==BellPhase.Engaged && adjustments==1,
             "Bell late list cancels the side step before movement");
        var flicker=Approach();
        flicker.Step(22628,9,129,false,"",[],recover:true);
        test(flicker.Step(22830,9,129,true,"",[],occupiedOnly:true)==-1 &&
             flicker.AwaitingReply && flicker.Step(23500,9,129,false,"",moved,_=>true)==2,
             "Bell transient occupied flag before stepping must not consume the retry");
        var stoodStill=Approach();
        stoodStill.Step(22628,9,129,false,"",[],recover:true);
        test(stoodStill.Step(23000,9,129,false,"",recorded,_=>true,stepAside:_=>adjustments++)==-1 &&
             stoodStill.Step(23900,9,129,false,"",recorded,_=>true,stepAside:_=>adjustments++)==-1 &&
             stoodStill.Step(30628,9,129,false,"",recorded,recover:true)==-1 &&
             !stoodStill.Pending && adjustments==2,"Bell no movement times out without a second path or blind retry");
        var manual=Approach();
        manual.PositionError(17700,"当前位置无法进行该操作。");
        test(manual.Step(18600,9,129,false,"",recorded,recover:false,stepAside:_=>adjustments++)==-1 &&
             !manual.Pending && adjustments==2,"Bell no recovery permission means no move on position error");
        var dock=new Vector3(0,0,-1.5f);
        var side=BellStance.Options(Vector3.Zero,dock).First();
        test(BellStance.Safe(Vector3.Zero,dock,side,side) &&
             !BellStance.Safe(Vector3.Zero,dock,side,side+Vector3.UnitY*0.3f) &&
             !BellStance.Safe(Vector3.Zero,dock,side,new Vector3(float.NaN)) &&
             !BellStance.Options(Vector3.Zero,Vector3.Zero).Any() &&
             !BellStance.Options(Vector3.Zero,dock+Vector3.UnitY*2).Any(),
             "Bell local step excludes another floor, invalid and degenerate anchors");
        var missing=Approach();
        missing.Step(22628,9,129,false,"",[],recover:tour.BeforeFirstBell);
        test(missing.Searching && missing.RetryTarget==77 && missing.ApproachIndex<0 &&
             missing.Step(22830,9,129,false,"",recorded,_=>false)==-1 &&
             missing.Step(23630,9,129,false,"",moved,_=>true)==2 &&
             missing.Step(28630,9,129,false,"",[],recover:true)==-1 && missing.Phase==BellPhase.Stopped,
             "Bell 1.80m missing list allows one settled retry on the same bell, then stops");
        foreach(string guard in new[]{"lost","range","replaced","dialog","other map","other player","late list"})
        {
            var s=Approach();
            s.Step(22628,9,129,false,"",[],recover:true);
            BellCandidate[] recheck=guard switch{
                "lost"=>[],"range"=>[new(2,4f,true,false,false,77)],
                "replaced"=>[new(2,1.8f,true,true,true,88)],_=>recorded};
            test(s.Step(22910,guard=="other player"?8ul:9ul,guard=="other map"?137u:129u,guard=="late list",
                      guard=="dialog"?"busy":"",recheck)==-1 && !s.Pending && s.ApproachIndex<0,
                "Bell recovery cancels without another interaction or route · "+guard);
        }
        var occupied=Approach();
        occupied.Step(17830,9,129,true,"",[],occupiedOnly:true);
        occupied.Step(22630,9,129,true,"",[],recover:true,occupiedOnly:true);
        test(occupied.Phase==BellPhase.Opening && occupied.RetryTarget==0,
            "Bell busy flag without list waits without falsely claiming success or retrying");
        occupied.Step(22830,9,129,true,"",[]);
        test(occupied.Phase==BellPhase.Engaged &&
             tour.Handoff(22830,true,true,false,false)==BellHandoff.Wait &&
             tour.Handoff(24500,true,true,false,false)==BellHandoff.Ready,
             "Bell slow real list continues the same tour after the quiet period");
        var focus=new BellFocus();
        test(focus.Check(0,77,false,false,true)==FocusStep.Select &&
             focus.Check(200,77,false,false,true)==FocusStep.Wait &&
             focus.Check(400,77,true,false,false)==FocusStep.Ready &&
             focus.Check(600,78,true,false,false)==FocusStep.Stop,
            "Bell focus is selected once, verified on a later frame and cannot switch to a different bell");
        focus.Reset();
        test(focus.Check(1000,77,false,true,true)==FocusStep.Stop &&
             focus.Check(1000,77,false,true,false)==FocusStep.Select &&
             focus.Check(2000,77,false,true,false)==FocusStep.Stop,
            "Bell retry respects a player target change and cannot loop if selection fails");
        var ride=new BellMount();
        test(ride.Step(0,MountPhase.Air,true)==MountStep.Land &&
             ride.Step(200,MountPhase.Passenger,true)==MountStep.Manual &&
             ride.Step(400,MountPhase.Transition,true)==MountStep.Wait &&
             ride.Step(600,MountPhase.Ground,true)==MountStep.Wait &&
             ride.Step(1200,MountPhase.Ground,false)==MountStep.Wait &&
             ride.Step(1800,MountPhase.Ground,true)==MountStep.Wait &&
             ride.Step(2400,MountPhase.Ground,true)==MountStep.Dismount &&
             ride.Step(3100,MountPhase.Ground,true)==MountStep.Wait &&
             ride.Step(3300,MountPhase.Off,false)==MountStep.Wait &&
             ride.Step(4100,MountPhase.Off,true)==MountStep.Wait &&
             ride.Step(5000,MountPhase.Off,true)==MountStep.Ready,
             "Bell mounted path waits for safe landing, idle queue, one dismount and actual recovery");
        ride.Reset();
        test(ride.Step(100,MountPhase.Off,true)==MountStep.Ready &&
             ride.Step(200,MountPhase.Ground,true)==MountStep.Wait &&
             ride.Step(900,MountPhase.Ground,true)==MountStep.Dismount &&
             ride.Step(5100,MountPhase.Ground,true)==MountStep.Manual,
             "Bell on foot stays immediate and an unconfirmed dismount never spams the action");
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
