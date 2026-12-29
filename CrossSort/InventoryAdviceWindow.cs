using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record AdviceRow(StockTrend Trend,StockUse Use,int Bag,int Total,
        StockChoice? Band,StockChoice? Home,string Protection);
    private AdviceRow[]? adviceRows;
    private StockNeed[]? stockNeeds;

    private StockPolicy AdvicePolicy(List<Store> scope)=>new(settings,stockIndex,scope,supplyTree,Info,
        sessionLocks.Concat(deposits.Values.Select(p=>p.Item.Id)).ToHashSet());

    private IEnumerable<AdviceRow> BuildAdvice(List<Store> scope)
    {
        var policy=AdvicePolicy(scope);
        foreach(var t in trends.Values)
        {
            uint id=t.Id;
            var rule=settings.Rules.GetValueOrDefault(id);
            var use=t.Use(rule?.Quality??Quality.Any);
            if(use.Total==0 && t.Picks==0 && t.Destination==null || !StockItemExists(id))continue;
            string reason=policy.Protection(id);
            var band=reason=="" && !settings.TransitOnly?t.Suggest(Info(id).Limit):null;
            string? home=reason==""?policy.Recommend(t):null;
            yield return new(t,use,stockIndex.Stock(id,rule,true),stockIndex.Stock(id,rule),
                band!=null?new(id,band):null,home!=null?new(id,Home:home):null,
                reason!=""?reason:settings.TransitOnly?"背包仅中转":Info(id).Limit<=1?"不可堆叠":"");
        }
    }

    private bool AdviceTable(string name,(string Label,int Width)[] columns,params int[] numbers)
    {
        float available=ImGui.GetContentRegionAvail().X;
        if(!ImGui.BeginTable(name,columns.Length,ImGuiTableFlags.ScrollX|ImGuiTableFlags.ScrollY|
            ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerV))return false;
        ImGui.TableSetupScrollFreeze(1,1);
        float extra=Math.Max(0,available-
            (columns.Sum(x=>x.Width)*Scale+columns.Length*ImGui.GetStyle().CellPadding.X*2+ImGui.GetStyle().ScrollbarSize));
        for(int i=0;i<columns.Length;i++)
            ImGui.TableSetupColumn(columns[i].Label,ImGuiTableColumnFlags.WidthFixed,columns[i].Width*Scale+(i==0?extra:0));
        LedgerHeaders(columns.Length,numbers);
        return true;
    }
    private void AdviceItem(uint id,bool quality=false)
    {
        StockIcon(id);ImGui.AlignTextToFramePadding();
        string grade=quality?settings.Rules.GetValueOrDefault(id)?.Quality switch
            {Quality.HqOnly=>"HQ  ",Quality.NqOnly=>"NQ  ",_=>""}:"";
        if(ImGui.Selectable(grade+Name(id)))LookUp(id);
        if(ImGui.IsItemHovered())ImGui.SetTooltip($"{Name(id)}  #{id}\n查看库存、常用规则和上下限");
    }
    private void DrawLearnedAdvice(List<Store> scope,InventoryJournal book)
    {
        bool forecast=adviceTab==1;
        adviceRows??=BuildAdvice(scope).ToArray();
        StockChoice? Choice(AdviceRow row)=>forecast?row.Band:row.Home;
        var visible=adviceRows.Where(x=>AdviceMatch(x.Trend.Id) &&
            (forecast?x.Use.Total>0 || x.Trend.Picks>0:x.Home!=null))
            .OrderByDescending(x=>Choice(x)!=null)
            .ThenBy(x=>forecast?x.Use.Remaining(x.Bag)??double.MaxValue:-x.Trend.Picks)
            .ThenByDescending(x=>x.Use.Total).ThenBy(x=>x.Trend.Id).ToArray();
        var choices=visible.Select(Choice).OfType<StockChoice>().ToArray();
        pendingAdvice.IntersectWith(choices);
        if(forecast)
        {
            int ready=visible.Count(r=>r.Use.Daily!=null);
            if(visible.Length!=0)
                Hint($"可估算 {ready} 种 · 样本不足 {visible.Length-ready} 种    近 14 天至少有 3 天背包减少才估算用量");
            ImGui.TextWrapped("已排除已知搬运，仍可能含出售或交付。上下限取 2 天和 7 天用量，最多一组。样本不足时可按至少 3 天的出库中位数建议保留量。");
        }
        else ImGui.TextWrapped("近 14 天至少 3 天取用时优先推荐可容纳的鸟包，其次是常取仓。也会参考近 30 天最近 10 次入库中至少 3 次且占比达 75% 的去向。");
        if(visible.Length==0)
        {
            Hint(activityFilter!=""?"没有匹配的物品。":forecast?"还没有可分析的背包减少或出库记录。":"暂无合适的去向调整。已有规则、未参与或放不下的仓库会跳过。");
            return;
        }
        if(choices.Length>0)
        {
            if(Button($"全选可用 {choices.Length}"))pendingAdvice.UnionWith(choices);
            Same();ImGui.BeginDisabled(pendingAdvice.Count==0);
            if(Button("清空"))pendingAdvice.Clear();
            Same();
            bool apply=Primary($"应用所选{(forecast?"上下限":"首选仓")} {pendingAdvice.Count}");
            ImGui.EndDisabled();
            if(apply && pendingAdvice.Count>0)
            {
                int picked=pendingAdvice.Count;
                int applied=0;
                if(!demo && book==journal && character!=0 && character==book.Owner && player.ContentId==character && !dirty)
                {
                    var latest=StockTrends.Read(book,DateTime.UtcNow,scope.Select(s=>s.Key).ToHashSet());
                    applied=AdvicePolicy(scope).Apply(choices.Where(pendingAdvice.Contains),latest);
                    if(applied>0){bandEditing=0;ClearSuggestion();Change();}
                }
                pendingAdvice.Clear();adviceRows=null;
                activityNotice=$"新增{(forecast?"库存上下限":"单品首选仓")} {applied} 项。"+
                    (picked>applied?$"条件变化或仓位不足，跳过 {picked-applied} 项。":"")+
                    (forecast?"可在「补货与超储」核对取货。":"下次整理时生效。");
                return;
            }
            Flow(286*Scale);ImGui.TextDisabled("只新增规则，不移动物品。已有设置保留。");
        }
        if(forecast)
        {
            if(!AdviceTable("##forecast",[("物品",205),("背包 / 总量",107),("近 7 天",70),("前 7 天",70),
                ("日均",64),("背包可用",95),("合计可用",95),("上下限 / 依据",196)],1,2,3,4,5,6))return;
        }
        else if(!AdviceTable("##storageAdvice",[("物品",205),("建议首选仓",142),("取用天数",86),("取出数量",92),
            ("推荐依据",196),("当前分布",240)],2,3))return;
        try
        {
            foreach(var row in visible)
            {
                var t=row.Trend;
                ImGui.PushID((int)t.Id);ImGui.TableNextRow();ImGui.TableNextColumn();
                if(Choice(row) is {} pick)
                {
                    bool active=pendingAdvice.Contains(pick);
                    if(ImGui.Checkbox("##use",ref active))
                    {if(active)pendingAdvice.Add(pick);else pendingAdvice.Remove(pick);}
                    Same();
                }
                AdviceItem(t.Id,forecast);
                if(forecast)DrawForecastNumbers(row);
                else
                {
                    var home=row.Home!.Home!;
                    ImGui.TableNextColumn();Hint(SpaceLabel(home));
                    ImGui.TableNextColumn();NumericCell(t.Picks.ToString());
                    ImGui.TableNextColumn();NumericCell($"{t.Picked:N0}");
                    ImGui.TableNextColumn();Text(home=="bird" && t.Picks>=3?"常取物品，减少开铃":
                        home==t.Frequent?$"有 {t.Visits} 天从此仓取出":$"最近 {t.Samples} 次中存入 {t.Deposits} 次");
                    ImGui.TableNextColumn();ImGui.TextWrapped(string.Join("  ",stockIndex.Find(t.Id).Where(x=>x.Included)
                        .GroupBy(x=>x.Store.Key).Select(g=>$"{SpaceLabel(g.Key)} ×{g.Sum(x=>x.Item.Count)}")));
                }
                ImGui.PopID();
            }
        }
        finally{ImGui.EndTable();}
    }

    private void DrawForecastNumbers(AdviceRow row)
    {
        var u=row.Use;
        ImGui.TableNextColumn();NumericCell($"{row.Bag:N0} / {row.Total:N0}");
        ImGui.TableNextColumn();NumericCell($"{u.Recent:N0}");
        ImGui.TableNextColumn();NumericCell(u.Span>7?$"{u.Previous:N0}":"—");
        ImGui.TableNextColumn();NumericCell(u.Daily?.ToString("N1")??"—");
        void Days(int n)
        {
            ImGui.TableNextColumn();
            if(u.Remaining(n) is {} d)NumericCell($"{d:N1} 天",d<2?Amber:Aqua);
            else NumericCell("—");
        }
        Days(row.Bag);Days(row.Total);
        ImGui.TableNextColumn();
        if(row.Band?.Band is {} band)
            Hint($"{band.Low} → {band.High}  ·  "+(u.Daily!=null?$"近 {u.Span} 天":$"出库 {row.Trend.Picks} 天"));
        else ImGui.TextDisabled(row.Protection!=""?row.Protection:$"减少 {u.Days}/3 天 · 出库 {row.Trend.Picks}/3 天");
        if(ImGui.IsItemHovered())ImGui.SetTooltip($"近 {u.Span} 天，背包减少 {u.Days} 天，出库 {row.Trend.Picks} 天。\n背包与总量均按常用品质和参与范围统计。");
    }

    private void DrawBandAdvice()
    {
        stockNeeds??=StockAdvice.Needs(settings,stockIndex,supplyTree,Info)
            .OrderByDescending(r=>r.Refill).ThenByDescending(r=>r.Excess).ThenBy(r=>r.Id).ToArray();
        var rows=activityFilter==""?stockNeeds:stockNeeds.Where(r=>AdviceMatch(r.Id)).ToArray();
        var low=rows.Where(r=>r.Refill).Select(r=>r.Id).ToHashSet();
        suggestedPicks.IntersectWith(low);
        ImGui.TextWrapped("常用和启用的清单按品质合并。背包低于下限时建议补至上限，取货前会核对库存和预留空格。");
        if(rows.Length==0){Hint(activityFilter!=""?"没有匹配的物品。":"还没有补货目标。可从「消耗预测」勾选上下限，或设置常用数量、启用物资清单。");return;}
        if(Button($"全选不足项 {low.Count}"))suggestedPicks.UnionWith(low);
        Same();ImGui.BeginDisabled(suggestedPicks.Count==0);
        if(Button("清空"))suggestedPicks.Clear();
        Same();bool review=Primary($"核对补货 {suggestedPicks.Count}");ImGui.EndDisabled();
        if(review && StockAdvice.Refill(rows,suggestedPicks) is {} batch)
        {suggestedPicks.Clear();RefillKits(batch,true);return;}
        Flow(300*Scale);Hint($"待补 {low.Count} 种    可归还 {rows.Count(r=>r.Excess && !r.Blocked)} 种");
        if(!AdviceTable("##stockNeeds",[("物品",192),("目标来源",157),("背包可用",76),("下限 / 上限",109),
            ("补至",69),("可取",65),("仍缺",65),("建议",115)],2,3,4,5,6))return;
        try
        {
            foreach(var r in rows)
            {
                ImGui.PushID((int)r.Id);ImGui.TableNextRow();ImGui.TableNextColumn();
                if(r.Refill)
                {
                    bool picked=suggestedPicks.Contains(r.Id);
                    if(ImGui.Checkbox("##refill",ref picked)){if(picked)suggestedPicks.Add(r.Id);else suggestedPicks.Remove(r.Id);}
                    Same();
                }
                AdviceItem(r.Id,true);
                ImGui.TableNextColumn();Text(r.Source);
                ImGui.TableNextColumn();NumericCell(r.Demand.Bag.ToString());
                ImGui.TableNextColumn();NumericCell(r.Band is {} b?$"{b.Low} / {b.High}":"—");
                ImGui.TableNextColumn();NumericCell(r.Goal.Total==0?"—":r.Goal.Total.ToString());
                ImGui.TableNextColumn();NumericCell(r.Demand.Take.ToString(),r.Refill?Aqua:null);
                ImGui.TableNextColumn();NumericCell(r.Demand.Short.ToString(),r.Demand.Short>0?Amber:null);
                ImGui.TableNextColumn();
                if(r.Blocked)ImGui.TextDisabled("禁止补货");
                else if(r.Refill)ImGui.TextColored(r.Demand.Short>0?Amber:Aqua,r.Demand.Short>0?"库存不足":"可补齐");
                else if(r.Excess)
                {
                    if(ImGui.SmallButton("预览归还"))
                    {sortChoice.SelectGoal(r.ReturnGoal(settings));StartReview();}
                }
                else ImGui.TextDisabled("正常");
                ImGui.PopID();
            }
        }
        finally{ImGui.EndTable();}
    }
}
