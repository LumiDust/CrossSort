using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private Task<TradePoint[]>? historyWork;
    private CancellationTokenSource? historyCancel;
    private uint historyItem;
    private bool historyHigh;
    private bool historySaved;
    private void PollHistory(uint world)
    {
        if(historySaved || historyWork is not {IsCompletedSuccessfully:true} work || world==0 || historyItem==0)return;
        historySaved=true;
        var quote=Quote(historyItem).WithSales(work.Result,priceTime);
        if(!config.MarketPrices.TryGetValue(world,out var book))config.MarketPrices[world]=book=new();
        book[historyItem]=quote;
        SaveQuotes();
    }
    private void StopHistory()
    {
        historyCancel?.Cancel();historyCancel?.Dispose();
        historyCancel=null;historyWork=null;historyItem=0;historySaved=false;
    }
    private void DrawTradeHistory(uint id)
    {
        if(!ImGui.CollapsingHeader("挂价走势与近期成交"))return;
        if(ViewTab("NQ",!historyHigh))historyHigh=false;
        Same();if(ViewTab("HQ",historyHigh))historyHigh=true;
        var quote=Quote(id);
        var points=(quote.Trend??[]).Append(new(quote.Fetched,quote.Nq,quote.Hq))
            .Where(p=>p.At!=default && (historyHigh?p.Hq:p.Nq)>0).TakeLast(20).ToArray();
        Flow(220*Scale);ImGui.TextDisabled($"本地查询的最低挂价  ·  {points.Length} 次");
        if(points.Length>1)
        {
            var series=points.Select(p=>historyHigh?p.Hq:p.Nq).ToArray();
            var low=series.Min();var high=series.Max();
            var size=new Vector2(Math.Max(64,ImGui.GetContentRegionAvail().X),62*Scale);
            var origin=ImGui.GetCursorScreenPos();var pen=ImGui.GetWindowDrawList();
            ImGui.InvisibleButton("##spark",size);
            Vector2 Point(int i)=>origin+new Vector2(5+(size.X-10)*i/(series.Length-1),
                high==low?size.Y/2:6+(size.Y-12)*(1f-(float)(series[i]-low)/(high-low)));
            uint line=ImGui.GetColorU32(Aqua);
            for(int i=0;i<series.Length;i++)
            {
                if(i>0)pen.AddLine(Point(i-1),Point(i),line,1.7f*Scale);
                pen.AddCircleFilled(Point(i),2.5f*Scale,line);
            }
            if(ImGui.IsItemHovered())
            {
                int i=Math.Clamp((int)Math.Round((ImGui.GetMousePos().X-origin.X-5)/(size.X-10)*(series.Length-1)),0,series.Length-1);
                ImGui.SetTooltip($"{points[i].At.LocalDateTime:MM-dd HH:mm}   {series[i]:N0} 金币");
            }
            Text($"最低 {low:N0}    最高 {high:N0}    最近 {series[^1]:N0}");
        }
        else ImGui.TextDisabled("累计两次有效查价后显示走势。手动定价不计入曲线。");
        if(historyWork is {IsCompleted:false})
        {
            if(ImGui.SmallButton($"正在查 {Name(historyItem)} · 取消"))StopHistory();
            return;
        }
        ImGui.BeginDisabled(marketWorld==0 || demo);
        if(ImGui.SmallButton("查询近期成交"))ImGui.OpenPopup("##sales");
        ImGui.EndDisabled();
        if(ImGui.BeginPopup("##sales"))
        {
            Text($"向 Universalis 查询本服 #{marketWorld} 的 {Name(id)}");
            ImGui.TextDisabled("仅发送服务器和物品编号。更新估值，明细仅本次查看。");
            if(!demo && marketWorld!=0 && Button("确认查询"))
            {
                StopHistory();historyCancel=new();historyItem=id;
                historyWork=MarketFeed.History(marketHttp,marketWorld,id,historyCancel.Token);
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        if(historyItem!=id || historyWork==null)return;
        if(!historyWork.IsCompleted)return;
        if(!historyWork.IsCompletedSuccessfully)
        {
            _=historyWork.Exception;
            ImGui.TextColored(Amber,"成交查询失败，请稍后重试。");return;
        }
        var trades=historyWork.Result.Where(x=>x.Hq==historyHigh).ToArray();
        if(trades.Length==0){ImGui.TextDisabled("近期成交中暂无此品质记录。");return;}
        long quantity=trades.Sum(x=>(long)x.Quantity);
        decimal avg=trades.Sum(x=>(decimal)x.Price*x.Quantity)/quantity;
        ImGui.TextWrapped($"最近 {historyWork.Result.Length} 笔中该品质 {trades.Length} 笔   成交 {quantity:N0} 件   加权均价 {avg:N0}");
        if(Price(id,historyHigh) is {} unit)ImGui.TextColored(unit>avg*2?Amber:Aqua,$"参考价相对成交均价  {(unit/avg-1)*100:+0.0;-0.0;0}%");
        if(ImGui.BeginTable("##recent",3,ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg,new(0,154*Scale)))
        {
            ImGui.TableSetupColumn("成交时间");ImGui.TableSetupColumn("数量");ImGui.TableSetupColumn("成交单价");
            ImGui.TableSetupScrollFreeze(0,1);LedgerHeaders(3,1,2);
            foreach(var trade in trades)
            {
                ImGui.TableNextRow();ImGui.TableNextColumn();Text(trade.At.LocalDateTime.ToString("MM-dd HH:mm"));
                ImGui.TableNextColumn();NumericCell(trade.Quantity.ToString("N0"));
                ImGui.TableNextColumn();NumericCell(Coins(trade.Price));
            }
            ImGui.EndTable();
        }
    }
}
