using CrossSort;
using static CrossSort.TourAction;

internal static class TourTests
{
    internal static void Run(Action<bool,string> check)
    {
        var roster=new RetainerRow[]{new("C","丙",0),new("B","乙",1),new("A","甲",2),new("D","丁",3)};
        var list=new TourFrame(List:true);
        var poll=new RetainerTour(0,101,5,[],["A"],["A"]);
        poll.WaitForInitialList(true);
        check(poll.Handoff(200,true,true,false,false)==BellHandoff.Wait &&
              poll.Handoff(700,true,false,true,false,true)==BellHandoff.Wait &&
              poll.Handoff(4000,true,true,false,false)==BellHandoff.Wait &&
              poll.Handoff(4900,true,false,true,false,true)==BellHandoff.Wait &&
              poll.Handoff(8700,true,true,false,false)==BellHandoff.Wait &&
              poll.Handoff(10700,true,true,false,false)==BellHandoff.Wait &&
              poll.Handoff(10900,true,true,false,false)==BellHandoff.Ready &&
              poll.Step(10900,list,roster)==Choose && poll.Current?.Key=="A",
              "bell handoff waits through repeated venture polling and transient lists");
        var closed=new RetainerTour(0,101,5,[]);
        closed.WaitForInitialList(true);
        check(closed.Handoff(1,true,false,true,false,true)==BellHandoff.Wait &&
              closed.Handoff(5000,false,false,false,true)==BellHandoff.Wait &&
              closed.Handoff(7100,false,false,false,true)==BellHandoff.Reopen &&
              closed.Handoff(10000,false,false,false,true)==BellHandoff.Wait &&
              closed.Handoff(120002,true,false,true,false)==BellHandoff.Stop,
              "bell handoff reopens at most once and polling cannot extend timeout");
        var handoff=new RetainerTour(0,101,5,[],["A","C"],finishAt:"C");
        check(handoff.Step(0,list,roster)==Choose && handoff.Current?.Key=="A" &&
            handoff.Step(500,new(Active:"A",Menu:true))==OpenInventory &&
            handoff.Step(1000,new(Active:"A",Inventory:true,Stable:true))==CloseInventory &&
            !handoff.ContinueInPlace(1000,["A","C"]), "preflight cannot start movement before the last inventory");
        check(handoff.Step(1500,new(Active:"A",Menu:true))==Quit &&
            handoff.Step(2000,list,roster)==Choose && handoff.Current?.Key=="C" &&
            handoff.Step(2500,new(Active:"C",Menu:true))==OpenInventory &&
            handoff.Step(3000,new(Active:"C",Inventory:true,Stable:true))==CloseInventory &&
            !handoff.ContinueInPlace(3000,["C","D"]) && !handoff.ContinueInPlace(3000,["A","C"]) &&
            handoff.ContinueInPlace(3000,["C","A","C"]) && handoff.ReadCount==0 &&
            handoff.Phase==TourPhase.Inventory && handoff.Queue.Count==3,
            "reuse only the final preflight window and reject an unknown or mismatched route");
        check(handoff.Step(3600,new(Active:"C",Inventory:true,Stable:true))==CloseInventory &&
            handoff.Step(4100,new(Active:"C",Menu:true))==Quit &&
            handoff.Step(4600,list,roster)==Choose && handoff.Current?.Key=="A",
            "after in-place transfer return directly to next planned retainer");
        var recovery=new RetainerTour(0,101,5,[],["C","A"]);
        check(recovery.BeginReturn(0,roster[2]) && !recovery.BeginReturn(100,roster[2]) &&
            recovery.Step(550,new(Active:"A",Menu:true))==Quit && recovery.Step(1050,list,roster)==Choose &&
            recovery.ReadCount==0 && recovery.Current?.Key=="C","return from interrupted inventory then reread selected list from start");
        var moving=new RetainerTour(0,101,5,[],["C"],["C"]);
        check(!moving.BeginReturn(0,roster[2]),"execution cannot commandeer another open inventory");
        var job=new RetainerTour(0,101,5,["B","D"],["C","A"]);
        check(job.Step(0,new(Bell:false))==None && job.Step(700,list,roster)==Choose &&
            job.Queue.Count==2 && job.Current?.Key=="C","scope and displayed order");
        check(job.Step(1200,new(Active:"C",Talk:true))==Talk && job.Step(1300,new(Active:"C",Talk:true))==None &&
            job.Step(2100,new(Active:"C",Menu:true))==OpenInventory &&
            job.Step(2700,new(Active:"C",Menu:true))==None,"greeting and inventory menu dispatched once");
        check(job.Step(3200,new(Active:"C",Inventory:true))==None && job.ReadCount==0 &&
            job.Step(3700,new(Active:"C",Inventory:true,Stable:true))==CloseInventory &&
            job.Step(4200,new(Active:"C",Inventory:true,Stable:true))==None &&
            job.Step(4700,new(Active:"C",Menu:true))==Quit &&
            job.Step(5300,new(Active:"C",Talk:true))==Talk,"stable inventory then leave");
        var reordered=roster.Reverse().Select((x,i)=>x with{Index=i}).ToArray();
        check(job.Step(6200,list,reordered)==Choose && job.Current?.Key=="A" && job.Current.Index==1,
            "fresh row lookup after reordering, skip excluded entries");
        check(job.Step(6900,new(Active:"A",Menu:true))==OpenInventory &&
            job.Step(7600,new(Active:"A",Inventory:true,Stable:true))==CloseInventory &&
            job.Step(8200,new(Active:"A",Menu:true))==Quit &&
            job.Step(8700,list,reordered)==CloseList && job.Step(9300,list,reordered)==None &&
            job.Step(10000,new(Bell:false))==Commit && job.Step(12000,new(Bell:false))==None &&
            !job.Running && job.ReadCount==2,"commit exactly once after final list closes");
        var all=new RetainerTour(0,101,5,[]);
        check(all.Step(500,list,roster)==Choose && all.Queue.Count==4,"default includes all four retainers");
        check(all.Step(1100,new(Active:"A",Menu:true))==None && !all.Running,"reject incorrect active retainer");
        var missing=new RetainerTour(0,101,5,[],["D","Z"]);
        check(missing.Step(0,list,roster)==None && !missing.Running,"missing selected retainer cancels before first selection");
        var cancelled=new RetainerTour(0,101,5,[]);
        cancelled.Step(500,list,roster);
        cancelled.Stop("cancel");
        check(cancelled.Step(2000,new(Active:"C",Menu:true))==None && !cancelled.Running,"cancel blocks further callbacks");
        var prompt=new RetainerTour(0,101,5,[]);
        check(prompt.Step(100,new(Confirmation:true))==None && !prompt.Running,"confirmation stops without responding");
        var stalled=new RetainerTour(0,101,5,[]);
        stalled.Step(10,list,roster);
        check(stalled.Step(15100,new(Active:"C"))==None && !stalled.Running,"timeout cannot publish partial result");
        string[] entries=["金币管理　[现保管金币：999]","让雇员返回","道具管理　[现使用栏位：139/175]"];
        check(RetainerTour.MenuIndex(entries,"道具管理　[现使用栏位：]")==2 &&
            RetainerTour.MenuIndex(entries,"让雇员返回")==1 &&
            RetainerTour.MenuIndex(["金币管理","道具管理设置"],"道具管理")==-1 &&
            RetainerTour.MenuIndex(["道具管理","道具管理"],"道具管理")==-1,"CN menu recognition and ambiguous entry rejection");
    }
}
