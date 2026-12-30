using CrossSort;
using Stack=CrossSort.Stack;

internal static class ExchangePlanTests
{
    internal static void Run(Action<bool,string> test)
    {
        ExchangeOffer[] offers=[new(200,8,[501,502],1),new(200,3,[502],2),new(200,5,[501],2),
            new(200,5,[503],3),new(201,1,[504,505],4),new(202,1,[506],5),new(203,1,[506],5)];
        ExchangePlan Plan(uint[] targets,ExhibitState sword=ExhibitState.Unknown,bool history=true,bool split=false)=>
            ExchangePlan.Build(targets,id=>offers.Where(o=>o.Rewards.Contains(id)).ToArray(),
                id=>id is 501 or 504?sword:ExhibitState.Unknown,history,split);
        test(Plan([501,502,501]).Orders.Count==1 && Plan([501,502]).Costs[200]==8 &&
            Plan([501,502],split:true).Orders.Count==2 && Plan([502]).Costs[200]==3,
            "Exchange compares bundle and separate sword/shield costs, ignores repeated selections");
        test(Plan([504,505]).Orders.Count==1 && Plan([504,505]).Costs[201]==1 &&
            Plan([505],ExhibitState.Located).Costs.Count==0 && Plan([505],ExhibitState.Cached).Costs.Count==0,
            "Exchange charges one totem per pair and blocks duplicates in storage or cache");
        test(Plan([501],ExhibitState.History).Costs.Count==0 && Plan([501],ExhibitState.History,false).Costs[200]==5 &&
            Plan([502],ExhibitState.Located).Costs[200]==3 && Plan([506,507]).Costs.Count==0,
            "Exchange respects history selection and does not infer ambiguous currency or unknown recipes");
        var quotes=offers.SelectMany(o=>o.Rewards.Select(r=>(r,o))).ToLookup(p=>p.r,p=>p.o);
        ExchangeOffer? Quote(uint id)=>ExchangePlan.Quote(id,key=>quotes[key].ToArray(),_=>ExhibitState.Located).Offer;
        test(Quote(502)?.Cost==3 && Quote(505)==null && Quote(506)==null,
            "Exchange catalogue and plan agree on unique conflicts, single trades and ambiguous currency");
        var options=new Options();
        Stack Token(int count)=>new(200,false,count,999,1);
        Store At(string key,int n)=>new(key,key,[Token(n)],default);
        var index=new StockIndex([At("bag",2),At("A",4),At("B",20) with{Cached=true},At("C",50),
            new Store("locked","locked",[Token(90) with{Locked=true}],default)],key=>key!="C");
        var both=Plan([502,503]);
        ExchangeBalance Balance(bool stale=false)=>new ExchangeWallet(index,options,new(),stale,false).Read(200,both.Costs[200]);
        test(Balance() is {Spend:8,Bag:2,Take:4,Gap:2,Cached:20,Target:8} && Balance(true).Take==0,
            "Exchange spends shared tokens only once and excludes cached, locked and disabled stock");
        options.Rules[200]=new(2);options.StockBands[200]=new(1,2);
        options.Kits=[new(){Active=true,Items=new(){{200,new(2)}}}];
        test(Balance() is {Keep:2,Target:10,Gap:4},"Exchange protects independent everyday holdings once");
        options.Rules[200]=new(0);
        test(Balance().Keep==2,"Exchange keeps the entire original bag for zero amount rule");
        var enabled=new Options();
        enabled.Rules[200]=new(0);
        ExchangeBalance WithBag(int n,int spend=8)=>new ExchangeWallet(new StockIndex([At("bag",n)],_=>true),
            enabled,new(),false,false).Read(200,spend);
        var first=new Dictionary<uint,int>{{200,WithBag(2).Target}};
        var review=new ExchangeKitReview(enabled,1,first,_=>true);
        var linked=review.Apply(enabled,1,first,_=>true,_=>2)!;
        linked.Active=true;
        test(WithBag(10) is {Keep:2,Target:10,Gap:0} && WithBag(10,3).Target==5,
            "Exchange refill never counts newly withdrawn tokens as additional carry reserve");
        linked.Items[200]=new(12);
        test(WithBag(10).Keep==12,"Exchange never reuses the frozen reserve after a manual edit");
        enabled=new Options();
        enabled.Rules[200]=new(2);
        var initial=new ExchangeKitReview(enabled,1,first,_=>true);
        initial.Apply(enabled,1,first,_=>true,_=>2)!.Active=true;
        enabled.Rules[200]=new(0);
        enabled=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(
            Newtonsoft.Json.JsonConvert.SerializeObject(enabled))!;
        test(WithBag(2).Target==10 && WithBag(10).Target==10,
            "Exchange reserve survives changing fixed keep to keep-all and reloading the character");
        options.Rules[200]=new(1,Refill:false);
        test(Balance() is {Take:0,Allowed:false},"Exchange refuses prohibited refill");
        options.SetNoBag(200,true);
        test(!Balance().Allowed && Balance().Take==0,"Exchange cannot override a no-bag preference");
        var restored=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(Newtonsoft.Json.JsonConvert.SerializeObject(
            new Options{TrackedWeapons=[501,502]}))!;
        test(restored.TrackedWeapons.SetEquals([501,502]) && new Options().TrackedWeapons.Count==0,
            "Exchange goals round trip by character without shared state");
    }
}
