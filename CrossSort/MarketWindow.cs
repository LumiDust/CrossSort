using System.Net.Http;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly HttpClient marketHttp=new(new HttpClientHandler{AllowAutoRedirect=false})
        {Timeout=TimeSpan.FromSeconds(25),MaxResponseContentBufferSize=4*1024*1024};
    private sealed class QuoteJob(int total)
    {
        internal readonly CancellationTokenSource Stop=new();
        internal readonly int Total=total;
        internal volatile int Done;
        internal Task<MarketFeed.Result> Work=null!;
    }
    private QuoteJob? quotes;
    private uint marketWorld;
    private string marketStatus="",valueFilter="",valueKey="";
    private bool valuePage;
    private int valueMode;
    private bool splitValues=true,ascendingValues;
    private string valueSort="value";
    private (WarehouseValue Source,string Order,bool Ascending)? priceOrder;
    private ValueLine[] priceRows=[];
    private (ValueLine[] Rows,string Search,int Mode)? priceSelection;
    private ValueLine[] visiblePrices=[];
    private readonly Dictionary<string,long> visibleCounts=[];
    private decimal visibleAmount;
    private long visibleQuantity;
    private int visiblePriced;
    private int editNq,editHq;
    private readonly Dictionary<uint,bool> tradable=[];
    private WarehouseValue[] values=[];
    private StockIndex? valuedIndex;
    private DateTimeOffset priceTime,valueExpiry;
    private uint manualWorld;
    private readonly MarketQuote unknownPrice=new();
    private bool Marketable(uint id)
    {
        if(!tradable.TryGetValue(id,out bool result))
            tradable[id]=result=id>19 && data.GetExcelSheet<Item>().GetRowOrDefault(id) is {ItemSearchCategory.RowId:>0}
                && !Info(id).Untradable;
        return result;
    }
    private MarketQuote Quote(uint id)=>config.MarketPrices.GetValueOrDefault(marketWorld)?.GetValueOrDefault(id)??unknownPrice;
    private int? Price(uint id,bool hq)=>marketWorld==0 || !Marketable(id)?null:Quote(id).Unit(hq,priceTime);
    private decimal? Estimate(uint id,bool hq)=>marketWorld==0 || !Marketable(id)?null:Quote(id).Valuation(hq,priceTime);
    private string EstimateSource(uint id,bool hq)
    {
        var q=Quote(id);
        if(q.Manual(hq))return "手动价";
        if(q.SalesAt==default)return q.Fetched==default?"未查价":"请更新成交价";
        if(q.Sales(hq,priceTime) is not {} sales)return "成交价已过期";
        if(sales.Count<SalesSample.Minimum)return sales.Count==0?"暂无近期成交":$"仅 {sales.Count} 笔 · 未计";
        return $"成交中位 · {sales.Count} 笔";
    }
    private string PriceSource(uint id,bool hq)
    {
        var q=Quote(id);
        if(q.Manual(hq))return "手动";
        if(q.Fetched==default)return "未查价";
        if(priceTime-q.Fetched>=TimeSpan.FromDays(1))return "报价已过期";
        return q.Uploaded==default?$"查询 {q.Fetched.LocalDateTime:MM-dd HH:mm}":$"上传 {q.Uploaded.LocalDateTime:MM-dd HH:mm}";
    }
    private static string Coins(decimal? n)=>n?.ToString("#,0.##")??"—";
    private void StopQuotes()
    {
        StopHistory();priceSelection=null;priceOrder=null;visiblePrices=priceRows=[];visibleCounts.Clear();
        if(quotes is {} job){job.Stop.Cancel();job.Stop.Dispose();quotes=null;}
        marketStatus="";marketWorld=0;valuedIndex=null;values=[];
    }
    private void SaveQuotes()
    {
        valuedIndex=null;cleanupKey=null;
        try{pi.SavePluginConfig(config);}
        catch(Exception e){marketStatus="价格仅保存在本次会话，写入配置失败";log.Warning(e,"CrossSort 无法保存参考价");}
    }
    private void PollQuotes(uint world)
    {
        priceTime=DateTimeOffset.UtcNow;
        if(marketWorld!=world){StopQuotes();marketWorld=world;}
        PollHistory(world);
        if(quotes is not {} job || !job.Work.IsCompleted)return;
        quotes=null;job.Stop.Dispose();
        if(!job.Work.IsCompletedSuccessfully){marketStatus="查价中断，保留原报价";return;}
        var result=job.Work.Result;
        int priced=0;
        foreach(var (id,quote) in result.Prices)
        {
            var old=Quote(id);
            if(quote.Valuation(false,priceTime)!=null || quote.Valuation(true,priceTime)!=null)priced++;
            if(!config.MarketPrices.TryGetValue(world,out var book))config.MarketPrices[world]=book=new();
            book[id]=old.Updated(quote);
        }
        marketStatus=$"成交足量 {priced} 种 · 样本不足 {result.Prices.Count-priced} 种"+
            (result.Failed>0?$" · {result.Error} {result.Failed} 种未更新":"");
        if(result.Prices.Count>0)SaveQuotes();
    }
    private void QueryButton(IEnumerable<uint> ids,string label,bool primary=false)
    {
        if(quotes is {} job)
        {
            if(ImGui.SmallButton($"查价 {job.Done}/{job.Total} · 取消"))
            {
                job.Stop.Cancel();job.Stop.Dispose();quotes=null;marketStatus="已取消，保留原报价";
            }
            return;
        }
        ImGui.BeginDisabled(marketWorld==0 || demo || primary && !ids.Any(Marketable));
        if(primary?Primary(label):ImGui.SmallButton(label))ImGui.OpenPopup("##checkPrices");
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered() && marketStatus!="")ImGui.SetTooltip(marketStatus);
        if(!ImGui.BeginPopup("##checkPrices"))return;
        try
        {
            var query=ids.Where(Marketable).Distinct().ToArray();
            Text($"Universalis  ·  当前服务器 #{marketWorld}  ·  {query.Length} 种");
            ImGui.TextDisabled("仅发送区服与物品编号，不发送角色名和数量。");
            ImGui.TextDisabled("查询本服挂价和最近 20 笔成交。估值按近 30 天同品质成交中位数，至少 3 笔。");
            ImGui.TextDisabled("手动价格优先。挂价仅用于采购参考，查询结果缓存 24 小时。");
            if(query.Length>0 && marketWorld!=0 && !demo && Button("联网查价"))
            {
                var next=new QuoteJob(query.Length);
                next.Work=MarketFeed.Fetch(marketHttp,marketWorld,query,n=>next.Done=n,next.Stop.Token);
                quotes=next;marketStatus="";
                ImGui.CloseCurrentPopup();
            }
        }
        finally{ImGui.EndPopup();}
    }
    private void MarketAction(uint id)
    {
        bool vulcan=!demo && Marketable(id) && Partners().Vulcan && CommandAvailable("/vulcanmb");
        if(ImGui.SmallButton(vulcan?"复制并打开 Vulcan 市场":"复制物品名"))
        {
            ImGui.SetClipboardText(Name(id));
            if(vulcan)SendLinked("/vulcanmb");
        }
    }
    private void DrawHeldSummary(Stack item)
    {
        if(settings.StockHints==StockHintMode.Off)return;
        var counts=stockIndex.Find(item.Id).GroupBy(l=>l.Store.Name)
            .Select(g=>$"{g.Key} {g.Sum(x=>x.Item.Count)}").ToArray();
        foreach(var line in counts.Chunk(4))ImGui.TextDisabled("已读库存 · "+string.Join("   ",line));
        if(Estimate(item.Id,item.Hq) is {} unit)
            Text($"每个 {Coins(unit)} · 此格 {Coins(unit*item.Count)} 金币 · {EstimateSource(item.Id,item.Hq)}");
    }
    private void DrawItemMarket(uint id)
    {
        if(!Marketable(id)){ImGui.TextDisabled("不可在市场出售");return;}
        ImGui.PushID($"market{id}");
        Text($"库存估值   NQ {Coins(Estimate(id,false))}   HQ {Coins(Estimate(id,true))}");
        if(ImGui.IsItemHovered())ImGui.SetTooltip($"NQ {EstimateSource(id,false)}    HQ {EstimateSource(id,true)}");
        Text($"采购参考   NQ {Coins(Price(id,false))}   HQ {Coins(Price(id,true))}");
        if(ImGui.IsItemHovered())ImGui.SetTooltip($"NQ {PriceSource(id,false)}    HQ {PriceSource(id,true)}");
        Flow(74*Scale);QueryButton([id],"更新报价");
        Flow(70*Scale);
        if(ImGui.SmallButton("手动定价"))
        {
            manualWorld=marketWorld;editNq=Quote(id).ManualNq;editHq=Quote(id).ManualHq;ImGui.OpenPopup("##manualPrice");
        }
        if(ImGui.BeginPopup("##manualPrice"))
        {
            Text($"{Name(id)}  ·  本服单价");
            ImGui.TextDisabled("输入 0 恢复市场报价");
            ImGui.SetNextItemWidth(150*Scale);ImGui.InputInt("NQ",ref editNq,0);
            ImGui.SetNextItemWidth(150*Scale);ImGui.InputInt("HQ",ref editHq,0);
            if(manualWorld!=marketWorld)ImGui.CloseCurrentPopup();
            else if(marketWorld!=0 && !demo && Button("保存单价"))
            {
                var old=Quote(id);
                if(!config.MarketPrices.TryGetValue(marketWorld,out var book))config.MarketPrices[marketWorld]=book=new();
                book[id]=old with{ManualNq=Math.Max(0,editNq),ManualHq=Math.Max(0,editHq)};
                SaveQuotes();ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        Flow(160*Scale);MarketAction(id);
        Flow(110*Scale);
        if(ImGui.SmallButton("Universalis ↗"))Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{id}");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("在浏览器中打开该物品的市场行情页");
        if(marketStatus!="")ImGui.TextDisabled(marketStatus);
        DrawTradeHistory(id);
        ImGui.PopID();
    }

    private void DrawValuation(List<Store> scope)
    {
        if(valuedIndex!=stockIndex || priceTime>=valueExpiry)
        {
            values=WarehouseValue.Scope(scope,SortsStore,Marketable,Estimate);
            valuedIndex=stockIndex;
            valueExpiry=values[0].Rows.Select(x=>Quote(x.Id).SalesAt.AddDays(1)).Where(t=>t>priceTime)
                .DefaultIfEmpty(priceTime.AddDays(1)).Min();
        }
        var current=values.FirstOrDefault(x=>x.Key==valueKey)??values[0];
        valueKey=current.Key;
        if(values.Length==1){Hint("勾选参与仓库并刷新库存后即可估值。");return;}
        string LabelOf(WarehouseValue x)=>x.Key==""?"全部参与仓库":SpaceLabel(x.Key);
        float width=ImGui.GetContentRegionAvail().X;
        bool small=width<800*Scale;
        ImGui.SetNextItemWidth((small?148:192)*Scale);
        if(ImGui.BeginCombo("##valuationScope",LabelOf(current)))
        {
            foreach(var v in values)
                if(ImGui.Selectable($"{LabelOf(v)}    {(v.Priced==0?"未估价":Coins(v.Known))}###{v.Key}",v==current))
                {current=v;valueKey=v.Key;}
            ImGui.EndCombo();
        }
        Same();ImGui.SetNextItemWidth(Math.Clamp(width*0.27f,142*Scale,318*Scale));
        ImGui.InputTextWithHint("##priceSearch","查找物品名或 ID",ref valueFilter,64);
        if(valueFilter!=""){Same();if(Button("清空"))valueFilter="";}
        bool cached=scope.Any(s=>s.Cached && SortsStore(s.Key) && (valueKey=="" || valueKey==s.Key));
        string status=MissingScope || requiresRead?"部分库存未核实":cached?"含缓存库存":"已读库存";
        string source=$"本服 #{marketWorld}    {status}";
        if(width>675*Scale)RightButtons(source);else Flow(source);
        ImGui.TextColored(MissingScope || requiresRead?Amber:Rgb(colors.Muted),source);
        if(ImGui.IsItemHovered())ImGui.SetTooltip("估值使用整理前的已读数量，缓存可能与实际库存不同。\n选择「刷新库存」可重新核对数量。");

        DrawValueSummary(current,width);
        string[] tabs=[$"全部 {current.Rows.Length}",$"已估价 {current.Priced}",$"缺价 {current.Missing}",$"不可交易 {current.Excluded}"];
        for(int i=0;i<tabs.Length;i++)
        {
            if(i!=0)Flow(tabs[i]);
            if(ViewTab(tabs[i]+"###priceFilter"+i,valueMode==i))valueMode=i;
        }
        if(current.Key=="")
        {
            Flow(100*Scale);ImGui.Checkbox("分仓列示",ref splitValues);
        }
        Flow(252*Scale);ImGui.TextDisabled("近 30 天同品质成交中位数 · 至少 3 笔");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("按本服最近 20 笔成交分品质计算。样本不足列为缺价，挂价不计入估值。手动价优先。");
        decimal basis=current.Known;
        var layout=WorkspaceLayout.Valuation(width/Scale,current.Key=="");
        bool matrix=splitValues && current.Key=="";
        var depots=matrix?values.Skip(1).ToArray():Array.Empty<WarehouseValue>();
        if(matrix)layout=(false,true,width>=1150*Scale);
        if(valueSort is not ("name" or "count" or "value" or "unit") && !depots.Any(v=>v.Key==valueSort))
        {valueSort="value";ascendingValues=false;}
        int columns=4+depots.Length+(layout.Locations?1:0)+(layout.Share?1:0)+(layout.Source?1:0);
        var flags=ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|ImGuiTableFlags.NoSavedSettings|ImGuiTableFlags.BordersInnerV|ImGuiTableFlags.Resizable;
        if(matrix)flags|=ImGuiTableFlags.ScrollX;
        float warehouseWidth=matrix?Math.Clamp((width/Scale-755)/depots.Length,82,134):0;
        float inner=matrix?Math.Max(width-16*Scale,(656+(warehouseWidth+10)*depots.Length+(layout.Source?146:0))*Scale):0;
        if(!ImGui.BeginTable($"##values{layout}{depots.Length}",columns,flags,Vector2.Zero,inner))return;
        try
        {
            ImGui.TableSetupScrollFreeze(matrix?1:0,2);
            if(matrix)ImGui.TableSetupColumn("物品及品质",ImGuiTableColumnFlags.WidthFixed,Math.Clamp(width*0.18f,175*Scale,248*Scale));
            else ImGui.TableSetupColumn("物品及品质",ImGuiTableColumnFlags.WidthStretch,1.26f);
            if(layout.Locations)ImGui.TableSetupColumn("库存分布",ImGuiTableColumnFlags.WidthStretch,1);
            void Fixed(string label,float size)=>ImGui.TableSetupColumn(label,ImGuiTableColumnFlags.WidthFixed,size*Scale);
            foreach(var store in depots)Fixed(SpaceLabel(store.Key),warehouseWidth);
            Fixed("总数",small?60:70);Fixed("估值单价",small?90:98);Fixed("估值（金币）",small?124:132);
            if(layout.Share)Fixed("价值占比",matrix?116:width>=1160*Scale?155:110);
            if(layout.Source)Fixed("估值依据",130);
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            void Header(string? key)
            {
                if(!ImGui.TableNextColumn())return;
                string label=ImGui.TableGetColumnName();
                if(key==null){Text(label);return;}
                bool selected=valueSort==key;
                ImGui.PushID(ImGui.TableGetColumnIndex());
                ImGui.PushStyleVar(ImGuiStyleVar.SelectableTextAlign,new Vector2(key=="name"?0:1,0.5f));
                if(selected)ImGui.PushStyleColor(ImGuiCol.Text,Aqua);
                if(ImGui.Selectable(label+(selected?(ascendingValues?" ↑":" ↓"):"")+"###sort"))
                {ascendingValues=selected?!ascendingValues:key=="name";valueSort=key;}
                if(selected)ImGui.PopStyleColor();
                if(ImGui.IsItemHovered())ImGui.SetTooltip(label+" · 点击排序，再点反向");
                ImGui.PopStyleVar();ImGui.PopID();
            }
            Header("name");if(layout.Locations)Header(null);
            foreach(var store in depots)Header(store.Key);
            Header("count");Header("unit");Header("value");
            if(layout.Share)Header(null);
            if(layout.Source)Header(null);
            if(priceOrder!=(current,valueSort,ascendingValues))
            {
                priceRows=current.Sorted(valueSort,ascendingValues,Name);
                if(priceOrder is not {} last || last.Order!=valueSort || last.Ascending!=ascendingValues ||
                   last.Source.Key!=current.Key)ImGui.SetScrollY(0);
                priceOrder=(current,valueSort,ascendingValues);
            }
            var selection=(priceRows,valueFilter,valueMode);
            if(priceSelection!=selection)
            {
                if(priceSelection is {} old && (old.Search!=valueFilter || old.Mode!=valueMode))ImGui.SetScrollY(0);
                visiblePrices=priceRows.Where(row=>
                    (valueMode==0 || valueMode==1 && row.Unit!=null || valueMode==2 && row.Tradable && row.Unit==null ||
                     valueMode==3 && !row.Tradable) &&
                    (valueFilter=="" || Name(row.Id).Contains(valueFilter,StringComparison.OrdinalIgnoreCase) ||
                        row.Id.ToString().Contains(valueFilter))).ToArray();
                visibleCounts.Clear();visibleAmount=0;visibleQuantity=0;visiblePriced=0;
                foreach(var row in visiblePrices)
                {
                    if(row.Amount is {} amount){visibleAmount+=amount;visiblePriced++;}
                    visibleQuantity+=row.Count;
                    foreach(var (key,n) in row.Locations)visibleCounts[key]=visibleCounts.GetValueOrDefault(key)+n;
                }
                priceSelection=selection;
            }
            ImGui.TableNextRow();
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0,ImGui.GetColorU32(Aqua with{W=0.11f}));
            ImGui.TableNextColumn();ImGui.TextColored(Aqua,$"筛选合计    {visiblePrices.Length:N0} 项");
            if(layout.Locations){ImGui.TableNextColumn();ImGui.TextDisabled($"分布在 {visibleCounts.Count} 个仓库");}
            foreach(var depot in depots)
            {
                if(ImGui.TableNextColumn())NumericCell($"{visibleCounts.GetValueOrDefault(depot.Key):N0}",Aqua);
            }
            ImGui.TableNextColumn();NumericCell(visibleQuantity.ToString("N0"),Aqua);
            ImGui.TableNextColumn();NumericCell($"已估 {visiblePriced}");
            ImGui.TableNextColumn();NumericCell(visiblePriced>0?Coins(visibleAmount):"—",Aqua);
            if(layout.Share){ImGui.TableNextColumn();NumericCell(basis>0 && visiblePriced>0?(visibleAmount/basis).ToString("P1"):"—",Aqua);}
            if(layout.Source){ImGui.TableNextColumn();ImGui.TextDisabled("仅含可估价项");}
            foreach(var row in visiblePrices)DrawValueRow(row,basis,layout,depots);
            if(visiblePrices.Length==0)
            {
                ImGui.TableNextRow();ImGui.TableNextColumn();
                ImGui.TextWrapped(valueFilter!=""?"没有匹配的物品，请更换关键词。":valueMode==1?"暂无可用成交估值，点「更新报价」获取近期成交。":
                    valueMode==2?"没有缺价的可交易物品。":"当前范围没有此类物品。");
            }
        }
        finally{ImGui.EndTable();}
    }

    private void DrawValueSummary(WarehouseValue current,float width)
    {
        var pen=ImGui.GetWindowDrawList();
        var a=ImGui.GetCursorScreenPos();
        float pad=12*Scale,line=ImGui.GetTextLineHeight();
        var lead=current.Dominant;
        bool split=width<900*Scale && lead!=null;
        float height=2*pad+(split?2*line+7*Scale:line);
        pen.AddRectFilled(a,a+new Vector2(width,height),ImGui.GetColorU32(Rgb(colors.Panel)),6*Scale);
        var coin=a+new Vector2(pad+8*Scale,pad+line/2);
        uint gold=ImGui.GetColorU32(Gold);
        pen.AddCircle(coin,8*Scale,gold,24,1.5f*Scale);
        pen.AddQuad(coin-new Vector2(3*Scale,0),coin-new Vector2(0,4*Scale),
            coin+new Vector2(3*Scale,0),coin+new Vector2(0,4*Scale),gold,1.4f*Scale);
        var pos=a+new Vector2(pad+26*Scale,pad);
        pen.AddText(pos,gold,"库存估值");
        pos.X+=ImGui.CalcTextSize("库存估值").X+10*Scale;
        string total=current.Priced==0?"待查价":$"{Coins(current.Known)} 金币";
        pen.AddText(pos,ImGui.GetColorU32(Aqua),total);
        pos.X+=ImGui.CalcTextSize(total).X+16*Scale;
        if(lead!=null)
        {
            string grade=lead.Hq?"HQ":"NQ";
            string name=Name(lead.Id);
            string rest=current.Priced>1?$"    其余已估价物品 {Coins(current.Known-lead.Amount)} 金币":"";
            string label=$"{name} {grade} 占 {lead.Share(current.Known):P1}"+rest;
            if(split)pos=new(a.X+pad+26*Scale,a.Y+pad+line+7*Scale);
            if(pos.X+ImGui.CalcTextSize(label).X>a.X+width-pad)label=$"最高单项占 {lead.Share(current.Known):P1}"+rest;
            pen.AddText(pos,ImGui.GetColorU32(Gold),label);
        }
        else
        {
            string note=current.Priced==0?"可更新报价，或点击物品手动定价。":"按近期成交估算，挂价、缺价和不可交易物品未计入。";
            if(pos.X+ImGui.CalcTextSize(note).X<a.X+width-pad)pen.AddText(pos,ImGui.GetColorU32(Rgb(colors.Muted)),note);
        }
        ImGui.Dummy(new Vector2(width,height));
        if(ImGui.IsItemHovered())ImGui.SetTooltip("总额按整个所选仓库范围统计，不随下方筛选改变。\n手动价优先，其余仅使用近期成交中位数。挂价不计入估值。");
    }

    private void DrawValueRow(ValueLine row,decimal total,(bool Locations,bool Share,bool Source) layout,WarehouseValue[] depots)
    {
        float height=ImGui.GetFrameHeight();
        ImGui.TableNextRow(ImGuiTableRowFlags.None,height+2*ImGui.GetStyle().CellPadding.Y);
        ImGui.TableNextColumn();
        if(!ImGui.IsRectVisible(new Vector2(ImGui.GetContentRegionAvail().X,height)))return;
        ImGui.PushID((int)row.Id);
        ImGui.PushID(row.Hq?1:0);
        StockIcon(row.Id);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(row.Hq?Gold:Rgb(colors.Muted),row.Hq?"HQ":"NQ");Same();
        string name=Name(row.Id);
        if(ImGui.Selectable(name+"###priceItem"))LookUp(row.Id);
        string place=string.Join("    ",row.Locations.Select(x=>$"{SpaceLabel(x.Key)} ×{x.Count:N0}"));
        string source=!row.Tradable?"不可交易":EstimateSource(row.Id,row.Hq);
        if(ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip($"{name}    #{row.Id}\n{place}\n{source}    点击查看库存、配方与定价");
        }
        ImGui.PopID();ImGui.PopID();
        if(layout.Locations)
        {
            ImGui.TableNextColumn();
            string label=place;
            if(ImGui.CalcTextSize(place).X>ImGui.GetContentRegionAvail().X && row.Locations.Length>1)
                label=$"{SpaceLabel(row.Locations[0].Key)} ×{row.Locations[0].Count:N0}    等 {row.Locations.Length} 仓";
            ImGui.TextDisabled(label);
            if(ImGui.IsItemHovered())ImGui.SetTooltip(place);
        }
        foreach(var store in depots)
        {
            if(!ImGui.TableNextColumn())continue;
            int n=row.At(store.Key);
            if(n==0){NumericCell("·",Rgb(colors.Muted));continue;}
            var at=ImGui.GetCursorScreenPos();
            float size=ImGui.GetContentRegionAvail().X*n/row.Count;
            ImGui.GetWindowDrawList().AddRectFilled(at+new Vector2(0,2*Scale),at+new Vector2(size,height-2*Scale),
                ImGui.GetColorU32(Aqua with{W=0.12f}),3*Scale);
            NumericCell($"{n:N0}",Aqua);
            if(ImGui.IsItemHovered())ImGui.SetTooltip($"{SpaceLabel(store.Key)}   {n:N0} / {row.Count:N0}  ({(double)n/row.Count:P1})");
        }
        ImGui.TableNextColumn();NumericCell($"{row.Count:N0}");
        ImGui.TableNextColumn();NumericCell(row.Unit==null?(row.Tradable?"缺价":"不可交易"):Coins(row.Unit),
            row.Unit==null && row.Tradable?Amber:Rgb(colors.Muted));
        ImGui.TableNextColumn();NumericCell(Coins(row.Amount),row.Amount==null?Rgb(colors.Muted):Aqua);
        if(layout.Share)
        {
            ImGui.TableNextColumn();
            if(row.Amount==null)NumericCell("—",Rgb(colors.Muted));
            else
            {
                float fraction=(float)row.Share(total);
                float length=ImGui.GetContentRegionAvail().X-57*Scale;
                if(length>0)
                {
                    var pt=ImGui.GetCursorScreenPos()+new Vector2(0,height/2-2*Scale);
                    var pen=ImGui.GetWindowDrawList();
                    pen.AddRectFilled(pt,pt+new Vector2(length,4*Scale),ImGui.GetColorU32(Rgb(colors.Field)),2*Scale);
                    pen.AddRectFilled(pt,pt+new Vector2(Math.Max(Scale,length*fraction),4*Scale),
                        ImGui.GetColorU32(fraction>=0.5f?Gold:Aqua),2*Scale);
                }
                NumericCell(fraction<0.0001f?"<0.01%":fraction.ToString(fraction<0.01f?"P2":"P1"),fraction>=0.5f?Gold:Rgb(colors.Muted));
            }
        }
        if(layout.Source)
        {
            ImGui.TableNextColumn();ImGui.TextDisabled(source);
            if(ImGui.IsItemHovered() && row.Tradable)
                ImGui.SetTooltip($"{source}    采购参考 {Coins(Price(row.Id,row.Hq))}\n挂价不参与库存估值。");
        }
    }
}
