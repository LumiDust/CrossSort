namespace CrossSort;

internal static class StorageRequestTests
{
    internal static void Run(Action<bool,string> test)
    {
        const string id="edf1639023354d3681d793696efb9b51";
        static StorageRequest Request(int target)=>StorageRequest.Parse($"{id}|123|{target}",123)!;
        static Stack Item(uint id,int count=1,bool hq=false)=>new(id,hq,count,99,6);
        static Store StoreOf(string key,params Stack?[] slots)=>new(key,key,slots,default);
        static Plan Build(List<Store> stores,Options rules,QuickGoal goal)=>QuickStorage.Build(
            stores,rules,x=>x.ToString(),stores.ToDictionary(s=>s.Key,s=>s.Slots.ToArray()),[],[],null,null,goal);
        static bool Rejects(Action action)
        {
            try{action();return false;}
            catch(InvalidOperationException){return true;}
        }

        test(Request(1).Goal.FreeSlots==1 && Request(140).Goal.FreeSlots==140 &&
            StorageRequest.Parse($"{id}|{ulong.MaxValue}|140",ulong.MaxValue)!=null,
            "Storage accepts the complete bag range and 64-bit owners");
        var preferences=new Options{FreeByDefault=true,FreeSlotTarget=25,SpaceTarget=150};
        preferences.NormalizeKits();
        var choice=new SortChoice();
        choice.SelectGoal(QuickGoal.Space(preferences.SpaceTarget!.Value));
        test(choice.Goal(preferences) is {OnlySpace:true,FreeSlots:140,Refill:false,Arrange:false},
            "Storage shortcut remembers its own clamped target");
        choice.Reset();
        test(choice.Goal(preferences) is {OnlySpace:false,FreeSlots:25},
            "Storage shortcut never changes the usual sort target");
        test(new string?[]{null,"",$"{id}|123|0",$"{id}|123|141",$"{id}|123|+1",$"{id}|123| 1",
            $"{id}|123|1|1",$"{id}|123|1\0",$"{id}|123|１",$"{id}|124|20",$"{Guid.Empty:N}|123|20"}
            .All(s=>StorageRequest.Parse(s,123)==null) && StorageRequest.Parse($"{id}|0|20",0)==null,
            "Storage rejects invalid targets, extra options, replayable empty IDs and other characters");
        var lease=Request(20);
        lease.Start(2,1000,6);
        test(lease.Status=="running|6|-1|" && lease.Preview().StartsWith("preview|6|-1|") &&
            !lease.Check(124,2,1001,true) && !lease.Check(123,3,1001,true) &&
            lease.Check(123,2,5999,true) && lease.Check(123,2,10998) && !lease.Check(123,2,10999,true),
            "Storage lease enforces owner, territory and five-second heartbeat");
        string cancelled=lease.Stop(true,"取消");
        test(cancelled=="cancelled|-1|-1|取消" && !lease.Active && !lease.Check(123,2,11000,true) &&
            lease.Finish(20)==cancelled,"Storage cancelled request cannot be resurrected by late completion");
        test(Request(1).Stop(false,"库存变化|重新核对\r\n停止")=="failed|-1|-1|库存变化｜重新核对 停止",
            "Storage failures preserve a single four-field response");
        var empty=new Stack?[140];
        bool busy=true;
        long stamp=1;
        int reads=0;
        Stack?[]? Stable(Action? during=null)=>StorageRequest.ReadStableBag(()=>busy,()=>stamp,()=>
        {
            reads++;during?.Invoke();return empty;
        });
        test(Stable()==null && reads==0,"Storage does not count free slots during a pending inventory command");
        busy=false;
        test(Stable(()=>busy=true)==null,"Storage rejects a command queued during the bag read");
        busy=false;
        test(Stable(()=>stamp++)==null && Stable()==empty &&
            StorageRequest.ReadStableBag(()=>false,()=>stamp,()=>new Stack?[139])==null,
            "Storage accepts an empty bag only after a stable complete read");
        var idle=Request(140);
        idle.Start(2,0,140);
        var emptyBag=StoreOf("bag",empty);
        idle.Validate([emptyBag],QuickStorage.LocalGoal(emptyBag,new(),idle.Goal)!);
        const string finished="succeeded|140|140|";
        test(idle.Finish(140)==finished && !idle.Check(123,2,100,true) &&
            idle.Stop(true,"取消")==finished && idle.Finish(139)==finished,
            "Storage late polling and cancellation cannot change a completed no-op result");
        var close=new InventoryGate(WindowTarget.CloseStorageBird,123,2,0);
        test(!close.Bell && close.Step(0,false,true,true,false,null)==WindowAction.CloseBird &&
            close.Step(1,false,true,true,false,null)==WindowAction.Wait &&
            close.Step(2,false,false,true,false,null)==WindowAction.Wait &&
            close.Step(3,false,false,false,false,null)==WindowAction.Ready,
            "Storage closes its own saddlebag once and waits for both signals without opening the bell");
        var bird=Request(3);
        bird.Start(2,1000,1);
        var preview=new StorageBirdWindow();
        test(preview.ObserveBird(5) && !preview.ClaimBirdClose(5,true,false),
            "standalone space leaves a pre-opened saddlebag alone");
        preview.BeginBird();
        test(preview.ObserveBird(6) && !preview.ClaimBirdClose(6,true,true) &&
            preview.ClaimBirdClose(6,true,false) && !preview.ClaimBirdClose(6,true,false),
            "standalone preview requests one close only when idle");
        preview.BirdClosed();
        var execution=new StorageBirdWindow();
        execution.BeginBird();
        test(!preview.OpenedBird && execution.ObserveBird(8) && !execution.ObserveBird(9) &&
            !execution.ClaimBirdClose(9,true,false),"confirmed execution cannot close a replaced saddlebag");
        test(bird.ObserveBird(7) && !bird.ClaimBirdClose(7,true,false) && bird.BirdHint=="",
            "Storage cannot claim an existing player window on cancellation");
        bird.BeginBird();
        test(!bird.ClaimBirdClose(7,true,false) && bird.ObserveBird(0) && bird.ObserveBird(7) &&
            !bird.ClaimBirdClose(7,bird.Check(124,2,1500),false) &&
            !bird.ClaimBirdClose(7,bird.Check(123,3,1500),false) &&
            !bird.ClaimBirdClose(7,true,true) && !bird.ClaimBirdClose(8,true,false) &&
            bird.ClaimBirdClose(7,bird.Check(123,2,1500),false) && !bird.ClaimBirdClose(7,true,false),
            "Storage cancellation closes a verified idle saddlebag once for the original owner and zone");
        bird.BirdClosed();
        test(bird.Stop(true,"取消")=="cancelled|-1|-1|取消" && !bird.ClaimBirdClose(7,true,false),
            "Storage confirmed cancellation cannot close a later window");
        var changed=Request(3);
        changed.BeginBird();
        test(changed.ObserveBird(7) && !changed.ObserveBird(0) && !changed.ClaimBirdClose(7,true,false) &&
            changed.Stop(true,"取消").Contains("手动关闭"),
            "Storage relinquishes a disappearing saddlebag even if the player reopens it under the same ID");
        var pending=Request(3);
        pending.BeginBird();
        test(pending.ObserveBird(7) && !pending.ClaimBirdClose(7,true,true) &&
            pending.Stop(true,"取消").Contains("核对库存") && !pending.ClaimBirdClose(7,true,false),
            "Storage pending moves leave a manual check warning and no deferred close");
        var enough=Request(1);
        var spare=StoreOf("bag",Item(110),null,null);
        var noMoves=enough.Validate([spare],QuickStorage.LocalGoal(spare,new(),enough.Goal)!);
        test(noMoves.Count==0 && enough.Preview()=="preview|2|2|" && enough.Finish(2)=="succeeded|2|2|",
            "Storage already above target preserves all inventory and returns actual free slots");
        var task=Request(2);
        List<Store> scope=[StoreOf("bag",Item(110,15),Item(110,20),Item(111),Item(112),Item(113)),
            StoreOf("A",null,null),StoreOf("B",Item(112,25),Item(200,3))];
        var rules=new Options{ArrangeBackpack=true,RefillBackpackKits=true,
            Kits=[new(){Active=true,Items=new(){{200,new(3)}}}]};
        var plan=Build(scope,rules,task.Goal);
        var path=task.Validate(scope,plan);
        test(path.Target is {OnlySpace:true,Arrange:false,Refill:false} && path.Count==2 &&
            path.Visits[0].Key=="bag" && path.Goal["B"][0]==Item(112,26) && path.Goal["B"][1]==Item(200,3) &&
            path.PickupVisits==0 && task.Preview()=="preview|0|2|" && task.Finish(2)=="succeeded|2|2|" &&
            scope[0].Slots[0]==Item(110,15),"Storage merges before depositing and never applies optional top-ups or reordering");
        test(Rejects(()=>Request(2).Validate([scope[0],scope[1] with{Cached=true},scope[2]],plan)) &&
            Rejects(()=>Request(3).Validate(scope,plan)) &&
            Rejects(()=>Build(scope,rules,task.Goal with{Refill=true})) &&
            Rejects(()=>Build(scope,new(){TransitOnly=true},task.Goal)),
            "Storage denies stale scope, changed targets, withdrawals and transit-only mode");
        var guarded=new Options{Kits=[new(){Active=true,Items=new(){{103,new(2,2)}}}]};
        guarded.KeepInBag(101);
        guarded.KeepInBag(102,new(3,Pin:1));
        List<Store> protectedScope=[StoreOf("bag",Item(101),Item(102,8),Item(103,2,true),
            Item(104) with{Locked=true},Item(105)),StoreOf("A",null,null,null,null,null)];
        var partial=Request(5);
        var remaining=partial.Validate(protectedScope,Build(protectedScope,guarded,partial.Goal));
        test(remaining.Count==1 && remaining.Visits.Single().Moves.Single().Item.Id==105 &&
            partial.Preview().StartsWith("preview|0|1|") && partial.Finish(1).StartsWith("partial|1|1|"),
            "Storage reports partial relief without evicting protected, pinned, HQ kit or locked items");
        var drift=Request(2);
        drift.Validate(scope,plan);
        test(drift.Finish(1).StartsWith("failed|-1|2|") && drift.Finish(2)==drift.Result,
            "Storage result is bound to the confirmed live count and remains terminal on drift");
    }
}
