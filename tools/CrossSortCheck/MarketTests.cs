using System.Net;
using CrossSort;
using Stack=CrossSort.Stack;

internal static class MarketTests
{
    private const string Feed="""
        {"worldID":1167,"items":{
          "5333":{"itemID":5333,"worldID":1167,"minPriceNQ":0,"minPriceHQ":333,"lastUploadTime":1798437637653,
            "recentHistory":[{"hq":false,"pricePerUnit":332,"timestamp":1798293184,"quantity":3}]},
          "4552":{"itemID":4552,"worldID":1167,"minPriceNQ":98,"recentHistory":[]},
          "123":{"itemID":123,"worldID":1167,"minPriceNQ":0,"recentHistory":[]},
          "321":{"itemID":321,"worldID":1170,"minPriceNQ":3,"recentHistory":[]},
          "888":{"itemID":888,"worldID":1167,"minPriceNQ":333,"recentHistory":[]}}}
        """;
    private sealed class Mock(HttpStatusCode code,string response):HttpMessageHandler
    {
        public string? Url;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Url=request.RequestUri?.AbsoluteUri;
            return Task.FromResult(new HttpResponseMessage(code){Content=new StringContent(response)});
        }
    }
    internal static void Run(Action<bool,string> test)
    {
        var now=DateTimeOffset.UtcNow;
        var data=MarketFeed.Parse(Feed,1167,[5333,4552,123],now);
        test(data.Count==3 && data[5333].Unit(false,now)==null && data[5333].Unit(true,now)==333 &&
             data[5333].Uploaded.ToUnixTimeMilliseconds()==1798437637653,"Market local listings only, no DC, history or unknown IDs");
        test(data[4552].Unit(false,now)==98 && data[4552].Unit(true,now)==null && data[123].Unit(false,now)==null,
            "Market no other world, zero or grade substitution");
        var manual=data[4552] with{ManualNq=32};
        test(data[4552].Unit(false,now.AddDays(1))==null && manual.Unit(false,now.AddDays(2))==32 &&
            (manual with{ManualNq=0}).Unit(false,now)==98,"Market quote TTL, override and reset");
        var date=DateTimeOffset.FromUnixTimeSeconds(1798293184);
        const string highListing="""
            {"worldID":1167,"itemID":5333,"minPriceNQ":999999997,"recentHistory":[
                {"hq":false,"pricePerUnit":123,"quantity":5,"timestamp":1798293184},
                {"hq":false,"pricePerUnit":111,"quantity":3,"timestamp":1798293183},
                {"hq":false,"pricePerUnit":999999997,"quantity":999,"timestamp":1798293181},
                {"hq":true,"pricePerUnit":800,"quantity":4,"timestamp":1798293180},
                {"hq":false,"pricePerUnit":130,"quantity":4,"timestamp":1798293190},
                {"hq":false,"pricePerUnit":555,"quantity":4,"timestamp":1778293180}]}
            """;
        var quoted=MarketFeed.Parse(highListing,1167,[5333],date)[5333];
        test(quoted.Valuation(false,date)==123 && quoted.Unit(false,date)==999999997 &&
            quoted.SalesNq?.Count==3 && quoted.Valuation(true,date)==null,
            "Market extreme listing and single high-volume outlier cannot inflate the median, no cross-grade or stale sales");
        test(quoted.Valuation(false,date.AddDays(1))==null && (quoted with{ManualNq=9}).Valuation(false,date.AddDays(2))==9 &&
             new MarketQuote{Fetched=now,Nq=999999997}.Valuation(false,now)==null,
             "Market no automatic fallback to a stale listing, old cache or insufficient trades");
        var even=quoted.WithSales([new(date,true,20,1),new(date,true,23,1),new(date,true,25,1),new(date,true,90,2)],date);
        test(even.Valuation(true,date)==24 && even.Valuation(false,date)==null,
            "Market even median and no-trade exclusion");
        var half=quoted.WithSales([new(date,false,1,1),new(date,false,1,1),new(date,false,2,1),new(date,false,2,1)],date);
        test(half.Valuation(false,date)==1.5m && new ValueLine(100,false,1000,half.Valuation(false,date),true).Amount==1500,
            "Market fractional median retained through inventory multiplication");
        using var handler=new Mock(HttpStatusCode.OK,Feed);
        using var client=new HttpClient(handler);
        int completed=0;
        var fetch=MarketFeed.Fetch(client,1167,[0,5333,4552,4552,321],n=>completed=n,default).GetAwaiter().GetResult();
        test(handler.Url?.StartsWith("https://universalis.app/api/v2/1167/5333,4552,321?listings=1&entries=20&fields=")==true && handler.Url.Contains("items.recentHistory.timestamp") &&
            completed==2 && fetch.Failed==1 && fetch.Prices.Count==2,"Market outgoing request is scoped and deduplicated, partial response");
        foreach(var code in new[]{HttpStatusCode.TooManyRequests,HttpStatusCode.OK})
        {
            using var fail=new HttpClient(new Mock(code,"{}"));
            var result=MarketFeed.Fetch(fail,1167,[5333],_=>{},default).GetAwaiter().GetResult();
            test(result.Error!="" && result.Prices.Count==0 && result.Failed==1,$"Market failed batch {code} does not replace cache");
        }
        Store bag=new("bag","背包",[new Stack(5333,true,3,99,1),new Stack(4552,false,5,99,1)],default);
        Store bird=new("bird","鸟包",[new Stack(5333,false,4,99,1),new Stack(4552,false,1,99,1,true),new Stack(999,false,2,99,1)],default);
        int? Unit(uint id,bool hq)=>data.GetValueOrDefault(id)?.Unit(hq,now);
        var value=WarehouseValue.Read("",[bag,bird],id=>id!=999,(i,h)=>Unit(i,h));
        test(value.Known==3*333+6*98 && value.Rows.Length==4 && value.Missing==1 && value.Excluded==1,
            "Market combines same grade per warehouse, includes locked stock, distinguishes no quote");
        var split=value.Rows.Single(x=>x.Id==4552);
        test(split.Locations.SequenceEqual(new[]{("bag",5),("bird",1)}) && value.Priced==2 &&
            value.Dominant is {Id:5333,Hq:true} && value.Known-value.Dominant.Amount==588,
            "Market warehouse split, dominant price and remaining value");
        var onlyBird=WarehouseValue.Scope([bag,bird],key=>key!="bag",id=>id!=999,(i,h)=>Unit(i,h));
        test(onlyBird.Length==2 && onlyBird[1].Key=="bird" && onlyBird[0].Known==98 &&
            onlyBird[0].Rows.All(r=>r.Locations.All(l=>l.Key!="bag")) && onlyBird[0].Rows.All(r=>!r.Hq),
            "Market transit bag excluded from prices and quantities");
        var transit=WarehouseValue.Scope([bag],_=>false,_=>true,(i,h)=>Unit(i,h));
        test(transit.Length==1 && transit[0].Dominant==null && transit[0].Rows.Length==0 &&
            value.Rows.First().Share(0)==0,"Market empty selection has no query ids and no share");
        test(WorkspaceLayout.Valuation(615,true)==(false,false,false) &&
            WorkspaceLayout.Valuation(920,true)==(true,true,false) &&
            WorkspaceLayout.Valuation(920,false)==(false,true,true) &&
            WorkspaceLayout.Valuation(1350,true)==(true,true,true),"Market ledger adapts to narrow, medium and wide layouts");
        var stock=new StockIndex([bag,bird],_=>true);
        var options=new Options();
        var recipe=new Formula(77,91,3,new(){{5333,5},{4552,3}});
        var direct=new RecipeBatch(recipe,2).DirectNeeds();
        var cost=MaterialEstimate.Read(direct,stock,options,Unit);
        var empty=MaterialEstimate.Read(direct,stock,options,(_,_)=>null);
        test(empty.Summary(true)=="缺价 2 项" && empty.Summary(false)=="缺价 2 项" && empty.PerItem(6)==null,
            "Market no quotes never shows zero as material cost or budget");
        test(cost.Known==3918 && cost.PerItem(6)==653 && cost.Purchase==3*333+98 && cost.Missing==0,
            "Market yield and acquisition shortfall exclude protected supply");
        options.Rules[5333]=new(0,Quality.NqOnly);
        cost=MaterialEstimate.Read(direct,stock,options,Unit);
        test(cost.PerItem(6)==null && cost.MissingPurchase==1 && cost.Rows.Single(x=>x.Id==5333).Short==6 &&
            cost.Known==588 && cost.Purchase==98,"Market mandatory grade missing never implies free materials");
        options.Rules[5333]=new(0,Quality.Any,false);
        test(MaterialEstimate.Read(direct,stock,options,Unit).Purchase==7*333+98,"Market refill disabled follows restock rules");
        var mixed=new RecipeBatch(recipe,1){Mix=new Dictionary<uint,MaterialMix>{{5333,new(4,1,0,0)}}};
        cost=MaterialEstimate.Read(mixed.DirectNeeds(),stock,new(),Unit);
        test(cost.Missing==1 && cost.MissingPurchase==0 && cost.Purchase==333,"Market exact grade shortages independent of total missing prices");
        var tree=SupplyTree.Calculate(stock,new(),new(){{91,[recipe]},{92,[new(78,92,1,new(){{4552,2}})]}},
            new(){{91,new(77,3)},{92,new(78,2)}});
        cost=MaterialEstimate.Read(tree,stock,new(),Unit);
        test(cost.Rows.Length==2 && cost.Rows.Single(r=>r.Id==4552).Count==7 && cost.Purchase==2*98,
            "Market shared ingredient inventory deducted once across goals");
        test(StockHints.Target(6,true,true,false)==StockHints.Vendor &&
            StockHints.Target(2,true,true,false)==StockHints.Description &&
            StockHints.Target(6,true,true,true)==StockHints.Description &&
            StockHints.Target(6,false,false,false)==-1,"Inline hint selects existing vendor or description without adding a window");
    }
}
