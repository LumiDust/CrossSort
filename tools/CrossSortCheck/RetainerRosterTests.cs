using CrossSort;
using static CrossSort.TourAction;

internal static class RetainerRosterTests
{
    internal static void Run(Action<bool,string> check)
    {
        var slots=Enumerable.Range(1,RetainerRoster.Capacity)
            .Select(i=>new RetainerIdentity((ulong)i,"雇员"+i,true)).ToArray();
        var order=Enumerable.Range(0,slots.Length).Reverse().Select(i=>(byte)i).ToArray();
        var full=RetainerRoster.Available(slots,slots.Length,order)!;
        check(full.Count==10 && full.Keys.SequenceEqual(slots.Reverse().Select(s=>s.Id.ToString())),
            "all ten contracts can be active, in the game's display order");
        check(RetainerRoster.Available([..slots,new(11,"雇员11",true)],11,order)==null &&
            RetainerRoster.Available(slots,9,order)==null,
            "reject excess active retainers rather than truncating a partial roster");

        slots[1]=default;
        slots[2]=slots[2] with{Available=false};
        slots[7]=slots[7] with{Name="已改名"};
        var names=RetainerRoster.Available(slots,8,order)!;
        check(names.Count==8 && !names.ContainsKey("2") && !names.ContainsKey("3") &&
            names["8"]=="已改名" && names.ContainsKey("10"),
            "vacant and suspended slots never hide later retainers, rename retains ID");
        check(RetainerRoster.Available(slots,0,[0,0,0])!.Count==8 &&
            RetainerRoster.Available([new(1,"暂停",false)],1,[0]) is {Count:0} &&
            RetainerRoster.Available([default],0,[]) is {Count:0},
            "partial order is only a hint, verified empty is different from invalid");
        check(RetainerRoster.Available([new(1,"甲",true),new(1,"乙",false)],2,[])==null &&
            RetainerRoster.Available([new(1,"甲",true),new(2,"甲",true)],2,[])==null &&
            RetainerRoster.Available([new(1,"",true)],2,[])==null,
            "ambiguous manager identities are never silently collapsed");

        var visible=names.Values.Reverse().Select((name,i)=>(name,i<1?i:i+2)).ToArray();
        var rows=RetainerRoster.Bind(names,visible)!;
        check(rows.Count==8 && rows[^1]==new RetainerRow("10","雇员10",9) && rows[1].Index==3,
            "callback indices come from live UI even with holes and different order");
        check(RetainerRoster.Bind(names,visible[..^1])==null &&
            RetainerRoster.Bind(names,[..visible[..^1],("旧名",9)])==null &&
            RetainerRoster.Bind(names,[..visible[..^1],(visible[0].name,9)])==null &&
            RetainerRoster.Bind(names,[..visible[..^1],("雇员10",0)])==null,
            "reject partial, stale, repeated or ambiguous UI rows");
        var list=new TourFrame(List:true);
        var scan=new RetainerTour(0,123,456,["1"]);
        check(scan.Step(0,list,rows)==Choose && scan.Queue.Count==7 && scan.Current?.Index==3,
            "ordinary refresh discovers every live retainer except explicit exclusions");
        var paused=new RetainerTour(0,123,456,[],["3"],["3"]);
        check(paused.Step(0,list,rows)==None && !paused.Running,
            "confirmed transfer never substitutes a different retainer for a suspended one");
        var duplicate=new RetainerTour(0,123,456,[]);
        check(duplicate.Step(0,list,[rows[0],rows[0]])==None && !duplicate.Running,
            "duplicate IDs stop the tour before a callback");
        var empty=new RetainerTour(0,123,456,[]);
        check(empty.Step(0,list,null)==None && empty.Step(500,list,[])==CloseList,
            "wait for unread list, close a verified empty list without selecting anyone");
        var read=new RetainerTour(0,123,456,[],["1"]);
        check(read.Step(0,list,rows)==Choose && read.Step(500,new(Active:"1",Menu:true))==OpenInventory &&
            read.Step(1000,new(Active:"1",Inventory:true,Stable:true))==CloseInventory &&
            read.Step(1500,new(Active:"1",Menu:true))==Quit &&
            read.Step(2000,list,rows.Skip(1).ToArray())==None && !read.Running,
            "do not publish if the last read retainer disappears before returning to the list");
    }
}
