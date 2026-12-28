using System.Net.Http;
using System.Text.Json;

namespace CrossSort;

public sealed record QuotePoint(DateTimeOffset At,int Nq,int Hq);
internal sealed record TradePoint(DateTimeOffset At,bool Hq,int Price,int Quantity);

// A listing is an asking price, not evidence of value. Keep the summary
// separate from the two purchase quotes and never substitute the other grade.
public sealed record SalesSample(int Count,decimal Median)
{
    internal const int Minimum=3;
    internal static SalesSample Read(TradePoint[] trades,bool hq,DateTimeOffset now)
    {
        var units=trades.Where(t=>t.Hq==hq && t.At<=now && t.At>=now.AddDays(-30) && t.Price>0)
            .Select(t=>t.Price).Order().ToArray();
        int n=units.Length;
        return new(n,n<Minimum?0:((long)units[(n-1)/2]+units[n/2])/2m);
    }
}

public sealed record MarketQuote
{
    public DateTimeOffset SalesAt {get;init;}
    public SalesSample? SalesHq {get;init;}
    public SalesSample? SalesNq {get;init;}
    internal MarketQuote WithSales(TradePoint[] trades,DateTimeOffset now)=>this with
    {
        SalesAt=now,SalesHq=SalesSample.Read(trades,true,now),SalesNq=SalesSample.Read(trades,false,now)
    };
    internal SalesSample? Sales(bool hq,DateTimeOffset now)=>now>=SalesAt && now-SalesAt<TimeSpan.FromDays(1)
        ?hq?SalesHq:SalesNq:null;
    internal decimal? Valuation(bool hq,DateTimeOffset now)=>Manual(hq)?Unit(hq,now):
        Sales(hq,now) is {Count:>=SalesSample.Minimum,Median:>0} sample?sample.Median:null;
    public QuotePoint[] Trend {get;init;}=[];
    internal MarketQuote Updated(MarketQuote next)
    {
        IEnumerable<QuotePoint> history=Trend??[];
        if(Fetched!=default)history=history.Append(new(Fetched,Nq,Hq));
        if(next.SalesAt<SalesAt)next=next with{SalesAt=SalesAt,SalesHq=SalesHq,SalesNq=SalesNq};
        return next with{ManualHq=ManualHq,ManualNq=ManualNq,Trend=history.TakeLast(19).ToArray()};
    }
    public int Nq {get;init;}
    public int Hq {get;init;}
    public int ManualNq {get;init;}
    public int ManualHq {get;init;}
    public DateTimeOffset Fetched {get;init;}
    public DateTimeOffset Uploaded {get;init;}
    internal bool Manual(bool hq)=>(hq?ManualHq:ManualNq)>0;
    internal int? Unit(bool hq,DateTimeOffset now)
    {
        if(Manual(hq))return hq?ManualHq:ManualNq;
        int price=hq?Hq:Nq;
        return now>=Fetched && now-Fetched<TimeSpan.FromDays(1) && price>0?price:null;
    }
}

internal static class MarketFeed
{
    internal static TradePoint[] ReadHistory(string json,uint world,uint id)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.GetProperty("worldID").GetUInt32()!=world || root.GetProperty("itemID").GetUInt32()!=id)
            throw new InvalidDataException("成交记录与查询不符");
        return ReadEntries(root.GetProperty("entries"));
    }
    private static TradePoint[] ReadEntries(JsonElement entries)
    {
        List<TradePoint> result=[];
        foreach(var entry in entries.EnumerateArray())
        {
            if(entry.ValueKind!=JsonValueKind.Object ||
               !entry.TryGetProperty("hq",out var hq) || hq.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
               !entry.TryGetProperty("pricePerUnit",out var price) || price.ValueKind!=JsonValueKind.Number || !price.TryGetInt32(out int p) || p<=0 ||
               !entry.TryGetProperty("quantity",out var qty) || qty.ValueKind!=JsonValueKind.Number || !qty.TryGetInt32(out int n) || n<=0 ||
               !entry.TryGetProperty("timestamp",out var at) || at.ValueKind!=JsonValueKind.Number || !at.TryGetInt64(out long t) ||
               t is <=0 or >253402300799)continue;
            result.Add(new(DateTimeOffset.FromUnixTimeSeconds(t),hq.GetBoolean(),p,n));
        }
        return result.OrderByDescending(x=>x.At).Take(20).ToArray();
    }
    internal static async Task<TradePoint[]> History(HttpClient client,uint world,uint id,CancellationToken cancel)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,
            $"https://universalis.app/api/v2/history/{world}/{id}?entries=20&fields=itemID,worldID,entries.hq,entries.pricePerUnit,entries.quantity,entries.timestamp");
        request.Headers.UserAgent.ParseAdd("CrossSort/1.6 (+https://github.com/LumiDust/CrossSort)");
        using var response=await client.SendAsync(request,cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return ReadHistory(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false),world,id);
    }
    internal sealed record Result(Dictionary<uint,MarketQuote> Prices,int Failed,string Error);
    internal static Dictionary<uint,MarketQuote> Parse(string json,uint world,uint[] requested,DateTimeOffset now)
    {
        using var doc=JsonDocument.Parse(json);
        Dictionary<uint,MarketQuote> quotes=[];
        var root=doc.RootElement;
        if(root.GetProperty("worldID").GetUInt32()!=world)throw new InvalidDataException("服务器不符");
        static int Price(JsonElement row,string key)=>
            row.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.Number &&
            value.TryGetInt32(out int price) && price>0?price:0;
        void Add(JsonElement row,uint id)
        {
            if(row.ValueKind!=JsonValueKind.Object || !row.TryGetProperty("itemID",out var item) ||
               item.GetUInt32()!=id || !row.TryGetProperty("worldID",out var server) || server.GetUInt32()!=world ||
               !row.TryGetProperty("recentHistory",out var history) || history.ValueKind!=JsonValueKind.Array)return;
            DateTimeOffset upload=default;
            if(row.TryGetProperty("lastUploadTime",out var timestamp) && timestamp.ValueKind==JsonValueKind.Number &&
               timestamp.TryGetInt64(out long ms) && ms is >0 and <=253402300799999)
                upload=DateTimeOffset.FromUnixTimeMilliseconds(ms);
            var quote=new MarketQuote{Nq=Price(row,"minPriceNQ"),Hq=Price(row,"minPriceHQ"),Fetched=now,Uploaded=upload};
            quotes[id]=quote.WithSales(ReadEntries(history),now);
        }
        if(requested.Length==1)Add(root,requested[0]);
        else
        {
            var items=root.GetProperty("items");
            foreach(uint id in requested)
                if(items.TryGetProperty(id.ToString(),out var row))Add(row,id);
        }
        return quotes;
    }

    internal static async Task<Result> Fetch(HttpClient client,uint world,uint[] ids,Action<int> progress,CancellationToken token)
    {
        if(world==0)throw new ArgumentOutOfRangeException(nameof(world));
        Dictionary<uint,MarketQuote> prices=[];
        var items=ids.Where(id=>id>19).Distinct().ToArray();
        string error="";
        foreach(var batch in items.Chunk(50))
        {
            try
            {
                if(prices.Count>0)await Task.Delay(1100,token).ConfigureAwait(false);
                string[] fields=["itemID","worldID","lastUploadTime","minPriceNQ","minPriceHQ",
                    "recentHistory.hq","recentHistory.pricePerUnit","recentHistory.quantity","recentHistory.timestamp"];
                string select=batch.Length==1?string.Join(",",fields):"worldID,"+string.Join(",",fields.Select(f=>"items."+f));
                var url=$"https://universalis.app/api/v2/{world}/{string.Join(",",batch)}?listings=1&entries=20&fields={select}";
                using var request=new HttpRequestMessage(HttpMethod.Get,url);
                request.Headers.UserAgent.ParseAdd("CrossSort/1.6 (+https://github.com/LumiDust/CrossSort)");
                using var response=await client.SendAsync(request,token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                string body=await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                foreach(var (id,q) in Parse(body,world,batch,DateTimeOffset.UtcNow))prices[id]=q;
                progress(prices.Count);
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
            catch(OperationCanceledException){error="查价超时";break;}
            catch(HttpRequestException ex){error=ex.StatusCode is {} status?$"查价失败 HTTP {(int)status}":"无法连接报价服务";break;}
            catch(Exception){error="无法解析报价";break;}
        }
        return new(prices,items.Length-prices.Count,error);
    }
}

internal sealed record ValueLine(uint Id,bool Hq,int Count,decimal? Unit,bool Tradable)
{
    internal decimal? Amount=>Unit*(decimal)Count;
    internal (string Key,int Count)[] Locations {get;init;}=[];
    internal decimal Share(decimal known)=>known>0?(Amount??0)/known:0;
    internal int At(string key)=>Locations.FirstOrDefault(x=>x.Key==key).Count;
}
internal sealed record WarehouseValue(string Key,ValueLine[] Rows)
{
    internal decimal Known {get;}=Rows.Sum(r=>r.Amount??0);
    internal int Missing {get;}=Rows.Count(r=>r.Unit==null && r.Tradable);
    internal int Excluded {get;}=Rows.Count(r=>!r.Tradable);
    internal int Priced=>Rows.Length-Missing-Excluded;
    internal ValueLine? Dominant=>Rows.Length>1 && Rows[0].Share(Known)>=0.5m?Rows[0]:null;
    internal ValueLine[] Sorted(string by,bool ascending,Func<uint,string> name)
    {
        if(by=="value" && !ascending)return Rows;
        if(by=="name")return (ascending?Rows.OrderBy(x=>name(x.Id)):Rows.OrderByDescending(x=>name(x.Id))).ToArray();
        decimal? Metric(ValueLine row)=>by switch
        {
            "value"=>row.Amount,"unit"=>row.Unit,"count"=>row.Count,_=>row.At(by)
        };
        return Rows.OrderBy(x=>Metric(x)==null).ThenBy(x=>ascending?Metric(x):-Metric(x)).ToArray();
    }
    internal static WarehouseValue[] Scope(IEnumerable<Store> selected,Func<string,bool> included,
        Func<uint,bool> tradable,Func<uint,bool,decimal?> unit)
    {
        var active=selected.Where(s=>included(s.Key)).ToArray();
        return [Read("",active,tradable,unit),..active.Select(s=>Read(s.Key,[s],tradable,unit))];
    }
    internal static WarehouseValue Read(string key,IEnumerable<Store> stores,Func<uint,bool> tradable,Func<uint,bool,decimal?> unit)
    {
        var rows=stores.SelectMany(s=>s.Slots.OfType<Stack>().Select(x=>(s.Key,x.Id,x.Hq,x.Count)))
            .GroupBy(x=>(x.Id,x.Hq)).Select(group=>
        {
            var (id,hq)=group.Key;
            bool allowed=tradable(id);
            return new ValueLine(id,hq,group.Sum(x=>x.Count),allowed?unit(id,hq):null,allowed)
            {
                Locations=group.GroupBy(x=>x.Key).Select(g=>(g.Key,Count:g.Sum(x=>x.Count))).OrderByDescending(x=>x.Count).ToArray()
            };
        }).OrderByDescending(r=>r.Amount).ThenBy(r=>r.Id).ThenBy(r=>r.Hq).ToArray();
        return new(key,rows);
    }
}

internal sealed record IngredientValue(uint Id,int Count,int Short,int? Unit,string Grade)
{
    internal decimal? Cost=>Unit*(decimal)Count;
    internal decimal? Budget=>Short==0?0:Unit*(decimal)Short;
}
internal sealed record MaterialEstimate(IngredientValue[] Rows)
{
    internal decimal Known=>Rows.Sum(r=>r.Cost??0);
    internal decimal Purchase=>Rows.Sum(r=>r.Budget??0);
    internal int Missing=>Rows.Count(r=>r.Cost==null);
    internal int MissingPurchase=>Rows.Count(r=>r.Budget==null);
    internal string Summary(bool purchase)
    {
        decimal known=purchase?Purchase:Known;
        int missing=purchase?MissingPurchase:Missing;
        if(missing==0)return known.ToString("N0");
        return (known==0?"":$"{known:N0} + ")+$"缺价 {missing} 项";
    }
    internal decimal? PerItem(int yieldCount)=>yieldCount>0 && Missing==0 && Rows.Length>0?Known/yieldCount:null;

    // Replacement cost, not the historical price paid. Use the same shortage
    // calculation as the actual withdrawal plan, including locked items.
    internal static MaterialEstimate Read(SupplyTree tree,StockIndex stock,Options options,Func<uint,bool,int?> unit)
    {
        var lines=new List<IngredientValue>();
        foreach(var (id,count) in tree.Needs)
        {
            var mix=tree.Mix?.GetValueOrDefault(id)??default;
            var demand=Restock.Count(stock,options,id,count,tree.Mix?.GetValueOrDefault(id));
            var quality=options.Rules.GetValueOrDefault(id)?.Quality??Quality.Any;
            int? nq=unit(id,false),hq=unit(id,true);
            int Required(bool high,int required,int take)
            {
                if(required==0)return 0;
                int held=stock.Find(id).Where(x=>x.Included && x.Store.Key=="bag" && !x.Item.Locked &&
                    x.Item.Hq==high && StockIndex.Allowed(x.Item,quality)).Sum(x=>x.Item.Count);
                int left=Math.Max(0,required-held-take);
                lines.Add(new(id,required,left,high?hq:nq,high?"HQ":"NQ"));
                return left;
            }
            int shortH=Required(true,mix.RequiredHQ,demand.Hq);
            int shortN=Required(false,mix.RequiredNQ,demand.Nq);
            int other=count-mix.RequiredHQ-mix.RequiredNQ;
            if(other<=0)continue;
            bool high=quality==Quality.HqOnly || quality!=Quality.NqOnly &&
                (quality==Quality.HqFirst && hq.HasValue || !nq.HasValue && hq.HasValue ||
                 quality==Quality.Any && hq<nq);
            lines.Add(new(id,other,Math.Max(0,demand.Short-shortH-shortN),high?hq:nq,high?"HQ":"NQ"));
        }
        return new(lines.ToArray());
    }
}
