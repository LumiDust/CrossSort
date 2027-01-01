namespace CrossSort;

internal static class ListingPlanTests
{
    internal static void Run(Action<bool,string> test)
    {
        SaleSeller a=new("A","甲",18),b=new("B","乙",17),c=new("C","丙",12);
        static bool Blocked(ListingPlan plan)=>plan.Error.Length!=0 && plan.Waves.Length==0;
        static SaleSource[] Range(string key,int count)=>Enumerable.Range(0,count).Select(i=>new SaleSource(key,i)).ToArray();

        SaleSource[] mixed=[new("bag",0),new("A",174),new("bird",139),new("A",0),new("B",0)];
        var direct=ListingPlan.Build(mixed,[a,b,c],1,"A");
        test(Valid(direct,mixed,[a,b,c],1) && direct.Waves.Length==1 &&
            direct.Waves[0].Pickups.SequenceEqual([2]) && direct.Waves[0].Withdrawals(mixed).Length==0 &&
            direct.Waves[0].Visits is [{Seller:"A",Own:true,Indices:[1,3]},{Seller:"B",Own:true,Indices:[4]},
                {Seller:"B",Own:false,Indices:[2,0]}],
            "Listing plan reserves original retainers first and keeps both sale modes together");

        var preferred=ListingPlan.Build(Range("bag",5),[b,c,a],0,"A");
        test(preferred.Waves.Single().Visits is [{Seller:"A",Indices:[0,1]},{Seller:"C",Indices:[2,3,4]}],
            "Listing plan fills preferred room first then chooses a large enough seller");
        test(ListingPlan.Build(Range("bag",4),[a,b,c],0).Waves.Single().Visits is [{Seller:"C",Own:false}],
            "Listing plan avoids extra retainers when one seller suffices");

        SaleSource[] over=[..Range("A",4),new("bag",4),new("bird",0),new("bird",71),new("bird",139)];
        var split=ListingPlan.Build(over,[a,c],2);
        test(Valid(split,over,[a,c],2) && split.Waves.Length==3 &&
            split.Waves[0].Pickups.SequenceEqual([5,6]) && split.Waves[1].Pickups.SequenceEqual([7]) &&
            split.Waves[1].Withdrawals(over).SequenceEqual([2]) && split.Waves[2].Withdrawals(over).SequenceEqual([3]) &&
            split.Waves[0].Visits.Any(v=>v is {Seller:"A",Own:true,Indices:[0,1]}),
            "Listing plan splits bird first and withdraws only the exact excess from an overflowing owner");
        var full=a with{Occupied=20};
        var stock=Range("A",3);
        var route=ListingPlan.Build(stock,[a,b],1).Waves.Single().Route(stock);
        test(route is [{Seller:"A",MenuLabel:2378,Indices:[2]},{Seller:"A",MenuLabel:2381,Indices:[0,1]},
            {Seller:"B",MenuLabel:2380,Indices:[2]}],
            "Listing plan dispatches only overflow to the transfer menu, then sells own and player stock separately");
        CheckVisits(test,route);
        var borrowed=ListingPlan.Build(stock,[full,b],1,"A");
        test(Valid(borrowed,stock,[full,b],1) && borrowed.Waves.Length==3 &&
            borrowed.Waves.All(w=>w.Visits is [{Seller:"B",Own:false}] && w.Withdrawals(stock).Length==1),
            "Listing plan uses one free bag cell repeatedly when the owner has no market space");
        test(Valid(ListingPlan.Build(Range("A",2),[a],0),Range("A",2),[a],0) &&
            Blocked(ListingPlan.Build(Range("A",3),[a,b],0)) &&
            Blocked(ListingPlan.Build([new("bag",0),new("bird",0)],[b],0)),
            "Listing plan never counts space from a possible partial sale toward future transit");
        test(Blocked(ListingPlan.Build(over,[a,b],2)) && Blocked(ListingPlan.Build(Range("A",3),[a],1)) &&
            Blocked(ListingPlan.Build(Range("bag",4),[b],0)),
            "Listing plan rejects insufficient aggregate capacity without offering a partial batch");
        test(Blocked(ListingPlan.Build([new("bag",1),new("bag",1)],[a],1)) &&
            Blocked(ListingPlan.Build([new("bird",0),new("bird",0)],[a],2)) &&
            Blocked(ListingPlan.Build([new("A",2),new("A",2)],[a],0)) &&
            Blocked(ListingPlan.Build([new("B",0)],[a],1)) &&
            Blocked(ListingPlan.Build([new("bag",140)],[a],0)) &&
            Blocked(ListingPlan.Build([new("bird",140)],[a],1)) &&
            Blocked(ListingPlan.Build([new("A",175)],[a],0)) &&
            Blocked(ListingPlan.Build([new("bag",-1)],[a],0)),
            "Listing plan rejects duplicate, unavailable and out-of-range source slots");
        var single=Range("bag",1);
        test(Blocked(ListingPlan.Build([], [a],1)) && Blocked(ListingPlan.Build(single,[],1)) &&
            Blocked(ListingPlan.Build(single,[a,b],0,"C")) && Blocked(ListingPlan.Build(single,[a,a],0)) &&
            Blocked(ListingPlan.Build(single,[a,b with{Name=a.Name}],0)) &&
            Blocked(ListingPlan.Build(single,[a with{Occupied=-1}],0)) &&
            Blocked(ListingPlan.Build(single,[a with{Occupied=21}],0)) &&
            Blocked(ListingPlan.Build(single,[a],-1)) && Blocked(ListingPlan.Build(single,[a],141)),
            "Listing plan rejects an inconsistent roster, missing preference or impossible capacity");

        var all=Enumerable.Range(1,10).Select(i=>new SaleSeller(i.ToString(),"雇员"+i,0)).ToArray();
        SaleSource[] maximum=[..Range("bird",140),..Range("bag",60)];
        var large=ListingPlan.Build(maximum,all,5);
        test(Valid(large,maximum,all,5) && large.Waves.Length==28 &&
            Blocked(ListingPlan.Build([..maximum,new("bag",60)],all,5)),
            "Listing plan uses all 200 market slots across ten retainers with an expanded saddlebag");
    }

    private static void CheckVisits(Action<bool,string> test,SaleLeg[] route)
    {
        List<RetainerRow> rows=[new("A","甲",0),new("B","乙",1)];
        var keys=route.Select(l=>l.Seller).ToList();
        var job=new RetainerTour(0,1,1,[],keys.ToHashSet(),keys);
        var menu=new TourFrame(Active:"A",Menu:true);
        test(!job.CompleteSaleVisit(0) && job.Step(0,new(List:true),rows)==TourAction.Choose &&
            job.Step(500,menu)==TourAction.OpenInventory && job.CompleteSaleVisit(40000) &&
            !job.CompleteSaleVisit(40100) && job.Step(40500,menu)==TourAction.OpenInventory &&
            job.ReadCount==1 && job.Current==rows[0],
            "Listing plan reuses one summon when changing source and ignores duplicate receipts after long pricing");
        test(job.CompleteSaleVisit(70000) && job.Step(70500,menu)==TourAction.Quit &&
             job.Step(71000,new(List:true),rows)==TourAction.Choose && job.Current==rows[1] &&
             job.Step(71500,new(Active:"B",Menu:true))==TourAction.OpenInventory &&
             job.CompleteSaleVisit(73000) && job.Step(73500,new(Active:"B",Menu:true))==TourAction.Quit &&
             job.Step(74000,new(List:true),rows)==TourAction.CloseList &&
             job.Step(74500,new(Bell:false))==TourAction.Commit && !job.Running,
            "Listing plan changes sellers and waits for bell exit before next wave");
        var stopped=new RetainerTour(0,1,1,[],keys.ToHashSet(),keys);
        stopped.Step(0,new(List:true),rows);
        stopped.Step(500,new(Active:"B",Menu:true));
        test(stopped.Phase==TourPhase.Stopped && !stopped.CompleteSaleVisit(1000),
            "Listing plan never opens the wrong retainer's menu");
    }

    private static bool Valid(ListingPlan plan,SaleSource[] items,SaleSeller[] sellers,int freeBag)
    {
        if(plan.Error!="" || plan.Waves.Length==0)return false;
        var visits=plan.Waves.SelectMany(w=>w.Visits).ToArray();
        if(!visits.SelectMany(v=>v.Indices).Order().SequenceEqual(Enumerable.Range(0,items.Length)))return false;
        foreach(var w in plan.Waves)
        {
            var staged=w.Pickups.Concat(w.Withdrawals(items)).ToArray();
            if(staged.Length>freeBag || w.Visits.Length==0 ||
               w.Visits.DistinctBy(v=>(v.Seller,v.Own)).Count()!=w.Visits.Length)return false;
            if(!staged.Order().SequenceEqual(w.Visits.Where(v=>!v.Own).SelectMany(v=>v.Indices)
                   .Where(i=>items[i].Store!="bag").Order()))return false;
            foreach(var v in w.Visits)
                if(v.Indices.Length==0 || !sellers.Any(s=>s.Key==v.Seller) ||
                    v.Indices.Any(i=>v.Own!=(items[i].Store==v.Seller)))return false;
        }
        foreach(var seller in sellers)
        {
            var assigned=visits.Where(v=>v.Seller==seller.Key).ToArray();
            int free=20-seller.Occupied;
            if(assigned.Sum(v=>v.Indices.Length)>free || assigned.Where(v=>v.Own).Sum(v=>v.Indices.Length)!=
                Math.Min(free,items.Count(i=>i.Store==seller.Key)))return false;
        }
        return true;
    }
}
