using CrossSort;

internal static class ArmoryTests
{
    internal static void Run(Action<bool,string> test)
    {
        ItemFacts Info(uint id)=>new(id,"g"+id,10,1,true,2,60,(int)id,true,2,false,0,0,0);
        Stack Gear(uint id,bool held=false)=>new(id,false,1,1,7,held,true);
        var bag=new Stack?[140];bag[0]=Gear(20);
        var options=new Options();
        string Protected(bool set=false,bool worn=false,bool duplicate=false,bool enhanced=false,bool bond=false)=>
            ArmoryLayout.Protection(Gear(1),options,Info(1),set,worn,duplicate,enhanced,bond);
        test(ArmoryLayout.Registered(1,[1000001]) && ArmoryLayout.Registered(1,[1]) &&
            !ArmoryLayout.Registered(1,[2]) && Protected(set:true)!="","Armory all saved sets protect NQ and HQ");
        test(Protected()=="" && Protected(worn:true)!="" && Protected(duplicate:true)!="" &&
            Protected(enhanced:true)!="" && Protected(bond:true)!="",
            "Armory equipped, duplicates, modified and full bond protections");
        options.ProtectedGear.Add(1);
        test(Protected()!="" && ArmoryLayout.Protection(Gear(3),options,Info(3) with{Sub=360},false,false,false,false,false)!="",
            "Armory explicit gear lock and relic protection");
        options.ProtectedGear.Clear();
        options.StockBands[1]=new(1,1);
        test(Protected()!="","Stock band 1/1 protects the only equipment copy from automatic handling");
        options.StockBands.Clear();
        var kit=new SupplyKit{Active=true,Items={{1,new(1)}}};
        options.Kits.Add(kit);
        test(Protected()!="","Armory honors active supply lists");
        kit.Active=false;
        test(Protected()=="","Armory ignores inactive supply lists");
        ArmoryLayout layout=new([new("head",0,5),new("rings",5,3)],
            [Gear(1),Gear(2,true),null,Gear(4),Gear(3),null,Gear(7,true),Gear(8)],new string[8]);
        var path=layout.Arrange(bag,Info);
        bool Replay(Schedule plan)
        {
            var state=Schedule.Copy(plan.Before);
            foreach(var visit in plan.Visits)
            foreach(var step in visit.Moves)
            {
                if(step.Remote!=visit.Key || step.Ordinary)return false;
                step.Apply(state);
            }
            return state.All(pair=>plan.Goal[pair.Key].SequenceEqual(pair.Value));
        }
        test(Replay(path) && path.RetainerVisits==0 && path.FirstRetainer==null && path.Goal["bag"].SequenceEqual(bag) &&
             path.Goal[ArmoryLayout.Key].SequenceEqual(new Stack?[]{Gear(4),Gear(2,true),Gear(3),Gear(1),null,Gear(8),Gear(7,true),null}),
             "Armory internal sort preserves part boundaries, locked slots, and backpack");
        test((layout with{Items=path.Goal[ArmoryLayout.Key]}).Arrange(bag,Info).Count==0,
            "Armory stable ordering needs no second pass");
        var job=new TransferRun(path,1,2);
        test(path.InternalArmory && path.ExpectedOpens(false,false)==0 && !job.AtBellBoundary &&
            job.NextRetainers().Count==0,"Armory internal sort never requests bell or retainer checks");
        var changed=layout.Items.ToArray();changed[0]=Gear(1,true);
        test(!job.Match(bag,changed),"Armory newly registered gear invalidates preflight");
        var tmp=Schedule.Copy(path.Before);
        var first=job.Current.Moves[0];job.Sent(first,100);first.Apply(tmp);
        test(job.Acknowledged(bag,tmp[ArmoryLayout.Key],600),"Armory local move requires exact slot confirmation");
        options.Rules[90]=new(Pin:1);
        options.ItemHomes[1]="A";options.ItemHomes[3]="bird";
        List<Store> scope=[new("bag","bag",bag,default),new("A","A",[null,Gear(4)],default),
            new("bird","bird",[null,null],default)];
        var deposit=layout.Deposit(scope,options,[1,2,3,4],Info,out var skipped);
        test(Replay(deposit) && deposit.RetainerVisits==1 && deposit.Goal["A"][0]==Gear(1) &&
            deposit.Goal["bird"].Contains(Gear(3)) && deposit.Goal["bird"].Contains(Gear(4)) &&
            deposit.Goal["bag"].SequenceEqual(bag) && deposit.Goal[ArmoryLayout.Key][1]==Gear(2,true) &&
            deposit.Goal[ArmoryLayout.Key][7]==Gear(8) && skipped.Count==0 &&
            deposit.Visits[0].Moves.All(m=>m.To.Slot>=2),"Armory only selected items deposit by rule through unreserved cells");
        options.ItemHomes[4]="B";
        var multi=layout.Deposit([..scope,new("B","B",[null],default)],options,[1,3,4],Info,out skipped);
        var pieces=multi.Visits[0].Moves.ToDictionary(m=>m.To,
            m=>new GearPiece(m.Item.Id,1,30-m.To.Slot,m.Item.Hq,876,29500,130));
        GearPiece Read(Cell cell,Stack item)=>pieces[cell];
        var tour=new TransferRun(multi,1,2){ReadArmoryPiece=Read};
        tour.Executing=tour.UsingPreview=true;
        foreach(var move in multi.Visits[0].Moves)
        {
            var piece=pieces[move.To];
            tour.Sent(move,0,slots:new MoveSlots(100,(ushort)move.From.Slot,piece.Container,(ushort)piece.Slot));
            test((ArmoryContinuation.Capture(tour)?.Remaining.Length??0)==tour.Completed,
                "Armory pending withdrawals do not authorize deposits");
            test(tour.Acknowledged(tour.Expected["bag"],tour.Expected[ArmoryLayout.Key],500),
                "Armory pickup acknowledged at intended display slot");
            tour.Confirm(500);
        }
        tour.Visit++;tour.Index=0;
        test(!multi.InternalArmory && Replay(multi) && multi.RetainerVisits==2 &&
            tour.NextRetainers().SequenceEqual(["A","B"]) && multi.Visits.Last().Key=="bird",
            "Armory visits two retainers in one session before saddlebag");
        var reward=tour.Expected["bag"].ToArray();
        reward[10]=Gear(1);
        test(!tour.AcceptArmoryRewards(reward),"Armory rejects duplicate of a staged item");
        reward[10]=Gear(91);
        var driftedBag=reward.ToArray();driftedBag[multi.Visits[0].Moves[0].To.Slot]=null;
        test(!tour.AcceptArmoryRewards(driftedBag) && tour.AcceptArmoryRewards(reward) &&
            !tour.BellBagChanged(reward) && tour.Path.Goal["bag"][10]==Gear(91) &&
            tour.Path.Goal["bag"].OfType<Stack>().Count()==2,
            "Armory preserves unrelated rewards and rejects changes to staging slots");
        var continuation=ArmoryContinuation.Capture(tour)!;
        var available=tour.Expected.Select(p=>new Store(p.Key,p.Key,p.Value,default)).ToList();
        int checkedGear=0;
        var resumed=continuation.Recheck(1,2,available,options,Info,(cell,item)=>{checkedGear++;return Read(cell,item);});
        test(checkedGear==3 && resumed.Count==3 && Replay(resumed) && resumed.Goal["bag"][10]==Gear(91) &&
            resumed.Visits.All(v=>v.Key!=ArmoryLayout.Key),"Armory continuation checks pending deposits without a second pickup");
        static bool Refused(Action action)
        {
            try{action();return false;}
            catch(InvalidOperationException){return true;}
        }
        test(Refused(()=>continuation.Recheck(1,2,available,options,Info,(_,_)=>throw new InvalidOperationException())),
            "Armory continuation refuses newly protected equipment");
        test(Refused(()=>continuation.Recheck(2,2,available,options,Info,Read)) &&
             Refused(()=>continuation.Recheck(1,3,available,options,Info,Read)),
             "Armory receipts stay bound to the same character and territory");
        var next=resumed.Visits[0].Moves[0];
        var original=pieces[next.From];
        GearPiece[] replacements=[original with{Crafter=42},original with{Condition=29999},original with{Bond=2},
            original with{Container=0},original with{Slot=0}];
        foreach(var replacement in replacements)
        {
            pieces[next.From]=replacement;
            test(Refused(()=>continuation.Recheck(1,2,available,options,Info,Read)) &&
                Refused(()=>ArmoryContinuation.GuardDeposit(resumed.Armory!,next,options,Info(next.Item.Id),Read)),
                "Armory rejects same-grade replacements both at review and dispatch");
        }
        pieces[next.From]=original;
        ArmoryContinuation.GuardDeposit(resumed.Armory!,next,options,Info(next.Item.Id),Read);
        var restarted=new TransferRun(resumed,1,2);
        restarted.Sent(next,100);
        var remainder=ArmoryContinuation.Capture(restarted)!;
        test(remainder.Remaining.Length==2 && remainder.Remaining.All(m=>m.From!=next.From) &&
            remainder.Recheck(1,2,available,options,Info,Read).Count==2,
            "Armory continuation retains original receipts but excludes unverified deposits after a second stop");
        var remapped=new TransferRun(multi,1,2){ReadArmoryPiece=Read};
        var withdrawal=remapped.Current.Moves[0];
        remapped.Sent(withdrawal,0,slots:new MoveSlots(100,0,1,0));
        test(Refused(()=>remapped.Confirm(500)) && ArmoryContinuation.Capture(remapped)==null,
            "Armory physical destination mismatch cannot authorize a continuation");
        var redirected=new Options();
        redirected.SetDestinations(7,["bag"]);
        bool rejected=false;
        try{continuation.Recheck(1,2,available,redirected,Info,Read);}
        catch(InvalidOperationException){rejected=true;}
        test(rejected && layout.Deposit(scope,redirected,[1],Info,out _).Count==0,
            "Armory continuation stops when category is now reserved for bag, just like a new deposit");
        redirected.SetDestinations(7,["A","B","bird","bag"]);
        test(continuation.Recheck(1,2,available,redirected,Info,Read).Count==3,
            "Armory continuation keeps explicit warehouse choices ahead of the bag fallback");
        options.ItemHomes[1]="bag";
        var keep=layout.Deposit(scope,options,[1],Info,out skipped);
        test(keep.Count==0 && skipped.ContainsKey(1),"Armory respects explicit bag preference");
        options.Strict.Add("bird");options.ItemHomes.Clear();
        var full=layout.Deposit(scope,options,[4],Info,out skipped);
        test(full.Count==0 && skipped.ContainsKey(4),"Armory strict store and unique conflict retain original item");
        options.Strict.Clear();
        var tiny=scope.ToList();tiny[0]=new("bag","bag",[Gear(20),null,null],default);
        var partial=layout.Deposit(tiny,options,[1,3],Info,out skipped);
        test(Replay(partial) && partial.Count==2 && skipped.ContainsKey(3) &&
            partial.Goal[ArmoryLayout.Key][4]==Gear(3),"Armory partial deposit stays within free bag slots");
        var random=new Random(172);
        bool ok=true;
        for(int n=0;n<100;n++)
        {
            var slots=Enumerable.Range(1,85).Select(i=>random.Next(5)==0?null:Gear((uint)i,random.Next(3)==0))
                .OrderBy(_=>random.Next()).ToArray();
            var rack=new ArmoryLayout([new("weapons",0,50),new("armor",50,35)],slots,new string[85]);
            var move=rack.Arrange(bag,Info);
            ok&=Replay(move) && Enumerable.Range(0,slots.Length).All(i=>slots[i]?.Locked!=true ||
                slots[i]==move.Goal[ArmoryLayout.Key][i]) &&
                (rack with{Items=move.Goal[ArmoryLayout.Key]}).Arrange(bag,Info).Count==0;
        }
        test(ok,"Armory 100 random inventories maintain locks and converge");
    }
}
