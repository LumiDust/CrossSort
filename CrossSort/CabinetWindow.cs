using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record CabinetReview(CabinetBatch Batch,InnVisit? Inn,GearJourney Trip,ulong Owner,
        long Started,GearNavigation Path,CabinetRun Run,GearOrder[] Later);
    private readonly Dictionary<uint,List<uint>> cabinetChoices=[];
    private readonly Dictionary<(uint Box,uint Target),Cell> cabinetSources=[];
    private CabinetReview? cabinetReview;
    private bool cabinetConsent;
    private string cabinetProblem="";

    private void ResetCabinet()
    {
        repairReview=null;
        cabinetSources.Clear();cabinetChoices.Clear();cabinetReview=null;cabinetConsent=false;cabinetProblem="";
        singleInn=null;singleTrip=null;travelPick=null;singleTravelConsent=false;
    }

    private void CabinetToolbar(GearRow[] rows)
    {
        // Keep selections across searches, but remove targets taken out of
        // consideration by a new live cabinet snapshot.
        if(cabinetChoices.Count!=0)
            foreach(var row in gearRows)
                if(cabinetChoices.TryGetValue(row.Advice.Id,out var selected))
                {
                    if(!CabinetEligible(row.Advice))cabinetChoices.Remove(row.Advice.Id);
                    else selected.RemoveAll(id=>row.Advice.Uses.Any(u=>u.Id==id && KnownCabinet(u)==true));
                }
        Same();if(ImGui.SmallButton("全选结果"))
            foreach(var row in rows)cabinetChoices.TryAdd(row.Advice.Id,[]);
        Flow("清空");if(ImGui.SmallButton("清空"))ResetCabinet();
    }

    private void CabinetCheckbox(GearAdvice a)
    {
        bool selected=cabinetChoices.ContainsKey(a.Id);
        if(ImGui.Checkbox("##cabinet",ref selected))
        {
            if(selected){cabinetChoices[a.Id]=[];gearSelected=a.Id;}
            else cabinetChoices.Remove(a.Id);
        }
        Same();
    }

    private void ReviewCabinet(List<Store> scope,bool early=false)
    {
        cabinetReview=null;cabinetConsent=false;cabinetProblem="";
        List<GearOrder> orders=[],later=[];
        List<string> skipped=[];
        try
        {
            foreach(var (id,wanted) in cabinetChoices)
            {
                try
                {
                    var a=gearRows.FirstOrDefault(x=>x.Advice.Id==id)?.Advice??
                        throw new InvalidOperationException("来源已不在范围内");
                    if(!CabinetEligible(a))throw new InvalidOperationException("已收录或含已收录部件");
                    if(a.ByJob)
                    {
                        if(wanted.Count==0)continue;
                        var rows=CabinetCopies.Assign(a,wanted,scope,cabinetSources);
                        foreach(var o in rows)
                        {
                            if(PickBlock(a,o.Target) is {Length:>0} why)throw new InvalidOperationException(o.Target.Name+" · "+why);
                            CheckGearStart(o,o!=rows[0] && rows[0].From.Key=="bag");
                        }
                        orders.Add(rows[0]);later.AddRange(rows.Skip(1));
                    }
                    else
                    {
                        var use=a.Uses.First(x=>x.Cabinet!=null);
                        var order=GearOrder.Create(a,use,null,null,scope,
                            cabinetSources.TryGetValue((a.Id,use.Id),out var pinned)?pinned:null);
                        CheckGearStart(order,false);
                        orders.Add(order);
                    }
                }
                catch(InvalidOperationException ex){skipped.Add(Name(id)+" · "+ex.Message);}
            }
            var batch=CabinetBatch.Plan(orders,scope,skipped,CurrentJob());
            if(early && FreshCabinetRead)
                batch=batch.WithCache(scope.Single(s=>s.Key=="bag").Slots.Count(x=>x==null),CachedBox);
            later.RemoveAll(o=>!batch.Lines.Any(p=>p.Item.Id==o.Item.Id));
            var run=new CabinetRun(batch);
            run.ScheduleCopies(later.ToArray());
            foreach(var row in batch.Lines.Where(o=>o.From.Key=="bag"))
                if(!run.Bind(BatchPiece(row.Item.Id,!row.Source.Box)))
                    throw new InvalidOperationException("无法核对来源物品。");
            var inn=batch.Lines.Length==0?null:ChooseInn();
            var trip=PlanTrip(inn==null?[]:[(1,inn.Clerk)]);
            cabinetReview=new(batch,inn,trip,character,Environment.TickCount64,settings.GearPath,run,later.ToArray());
            CheckCabinetSwitches(cabinetReview);
        }
        catch(Exception ex){cabinetProblem=ex.Message;}
    }

    private bool CabinetCurrent(CabinetReview review)=>review.Owner==character && review.Path==settings.GearPath &&
        review.Trip.Current(client.TerritoryType,settings) && Environment.TickCount64-review.Started<60000 &&
        review.Batch.Lines.Take(review.Batch.CachedBoxes).All(CachedBox) &&
        !review.Batch.Lines.Concat(review.Later).Any(o=>o.Outputs.Any(u=>KnownCabinet(u)==true));

    private void CheckCabinetSwitches(CabinetReview review)=>
        review.Batch.CheckSwitches(review.Later,CurrentJob(),use=>OpenerBlock(use,switching:true));

    private void StartCabinet(CabinetReview review,List<Store> scope)
    {
        var batch=review.Batch;
        if(!cabinetConsent || !ReferenceEquals(review,cabinetReview) || !CabinetCurrent(review) ||
           Environment.TickCount64-review.Started<1000 || batch.Lines.Length==0 || !Affordable(review.Trip) ||
           Running || native!=null || production!=null || demo || (batch.Pickup!=null || review.Later.Length>0) && requiresRead)
            throw new InvalidOperationException("任务、库存或路线已变化，请重新规划。");
        foreach(var o in batch.Lines)
        {
            if(!o.SourceCurrent(scope) ||
               o.From.Key=="bag" && !review.Run.Bind(BatchPiece(o.Item.Id,!o.Source.Box)))
                throw new InvalidOperationException("来源物品或格位有变化，请重新规划。");
            CheckGearStart(o,false);
        }
        foreach(var o in review.Later)
        {
            if(!o.SourceCurrent(CabinetCopies.AfterFirst(scope,o.Item.Id)))
                throw new InvalidOperationException("后续箱子来源已变化，请重新规划。");
            CheckGearStart(o,batch.Lines.Any(p=>p.Item.Id==o.Item.Id && p.From.Key=="bag"));
        }
        CheckCabinetSwitches(review);
        var all=batch.Lines.Concat(review.Later).ToArray();
        log.Information($"CrossSort 收藏柜计划 · 已选 {cabinetChoices.Count} 种 · 开箱 {all.Count(o=>o.Source.Box)} 个 · 未安排 {batch.Skipped.Length} 项");
        foreach(var o in all.Where(o=>o.Source.Box))
            log.Information($"CrossSort 计划开箱 #{o.Item.Id} · {SpaceLabel(o.From.Key)} 第 {o.From.Slot+1} 格 · {o.Target.OpeningJob??"整套"} · 预计收纳 {o.Outputs.Length} 件");
        foreach(string why in batch.Skipped)log.Information("CrossSort 未安排 "+why);
        BeginGearPickup(new(review.Run.Current,character){Storage=review.Run,Inn=review.Inn,Trip=review.Trip},batch.Pickup);
        ResetCabinet();
    }

    private void DrawCabinetReview(CabinetReview review,List<Store> scope)
    {
        var batch=review.Batch;
        var all=batch.Lines.Concat(review.Later).ToArray();
        int boxes=all.Count(o=>o.Source.Box),count=all.Sum(o=>o.Outputs.Length);
        int[] waves=batch.EstimateWaves(scope.Single(s=>s.Key=="bag").Slots.Count(x=>x==null));
        if(review.Later.Length>0)waves=[..waves,..Enumerable.Range(waves.Max()+1,review.Later.Length)];
        if(Button("返回修改")){cabinetSources.Clear();cabinetReview=null;cabinetConsent=false;return;}
        Same();if(Button("重新规划")){ReviewCabinet(scope);return;}
        Same();ImGui.TextColored(batch.Skipped.Length==0?Gold:Amber,$"开箱 {boxes} 个    预计收纳 {count} 件    未安排 {batch.Skipped.Length} 项");
        if(boxes>0)
        {
            bool early=batch.CachedBoxes>0;
            if(early || FreshCabinetRead && CachedBox(batch.Lines.First(o=>o.Source.Box)))
            {
                if(ImGui.Checkbox("仅本次提前开箱（自动寻路途中可开，收录变化可能导致重复开箱）",ref early))
                {ReviewCabinet(scope,early);return;}
            }
            else Hint("默认先到柜核对。本次登录实读收藏柜且首箱部件状态完整后，可勾选提前开箱。");
        }
        var worn=RepairLine.Worn(cabinetRepairs,cabinetChoices.Keys.Except(all.Select(o=>o.Item.Id)));
        var picks=gearRows.Where(r=>r.Advice.ByJob && cabinetChoices.ContainsKey(r.Advice.Id)).ToArray();
        bool changed=false;
        if(ImGui.BeginChild("##cabinetReview",new Vector2(0,Math.Max(120*Scale,ImGui.GetContentRegionAvail().Y-155*Scale)),true))
        {
            if(batch.Skipped.Length!=0)
            {
                ImGui.TextColored(Amber,"未安排 · 以下物品不会取件或开箱");
                foreach(var why in batch.Skipped)ImGui.TextWrapped(why);
                if(worn.Length>0)
                {
                    ImGui.Separator();
                    DrawRepairActions(worn);
                    if(repairNotice!="")ImGui.TextWrapped(repairNotice);
                }
                ImGui.Separator();
            }
            if(picks.Length>0)
            {
                ImGui.TextColored(Gold,"职业箱 · 每箱选择一件，自动切换到对应套装");
                foreach(var row in picks)
                {
                    StockIcon(row.Advice.Id);ImGui.Text(Name(row.Advice.Id));
                    changed|=DrawBoxTargets(row.Advice,scope);
                }
                ImGui.Separator();
            }
            if(batch.Lines.Length>0)
            {
                if(boxes>0)
                {
                    var counts=waves.Where(n=>n>0).GroupBy(n=>n).Select(g=>g.Count());
                    ImGui.TextColored(Aqua,$"预计分 {waves.Max()} 批开箱    每批统一开柜收纳");
                    ImGui.TextWrapped($"各批箱数    {string.Join(" + ",counts)}    按实际空位分批，换职业前先收纳。");
                }
                ImGui.TextWrapped("寻路方式    "+GearNavNames[(int)review.Path]);
                Hint(CabinetSummary());
                if(batch.CachedBoxes>0)
                    ImGui.TextWrapped($"按本次实读记录先开最多 {batch.CachedBoxes} 箱，首次开柜时统一核对并收纳。缓存可能滞后，重复装备留在身上。");
                else if(boxes>0)Hint("先开柜核对收录并收纳现有装备，再分批开箱。");
                ShowInn(review.Inn);ShowTravelPlan(review.Trip);
                if(review.Later.Length>0)
                {
                    ImGui.TextWrapped($"分 {review.Run.RoundCount} 轮取件。同名箱逐个处理，每轮收纳后再取下一箱，重新开柜核对。");
                    if(!settings.WalkToBell || settings.GearPath==GearNavigation.Manual)
                        ImGui.TextColored(Amber,"当前寻路设置可能需要自行靠近雇员铃或收藏柜。");
                }
                else if(batch.Pickup?.Visits.Any(v=>v.Key!="bird")==true)
                    ImGui.TextColored(Amber,"请在雇员铃附近开始，先统一取件再出发。");
            }
            for(int i=0;i<all.Length;i++)
            {
                var o=all[i];
                ImGui.Separator();StockIcon(o.Item.Id);
                ImGui.TextColored(Gold,Name(o.Item.Id)+"   ·   "+SpaceLabel(o.From.Key));
                Flow(234*Scale);ImGui.TextColored(Aqua,o.Source.Box?$"第 {waves[i]} 批 · "+(o.Source.ByJob?o.Target.OpeningJob+"开箱":"整套开箱")+$" · 需空 {CabinetBatch.Required(o)} 格":"直接收纳");
                if(o.Source.Box)
                {
                    var sources=CabinetCopies.Available(o.Source,scope);
                    if(sources.Length>1 && o.From.Key!="bag")
                    {
                        string LabelSource(Cell c)=>$"{SpaceLabel(c.Key)} · 第 {c.Slot+1} 格";
                        ImGui.SetNextItemWidth(Math.Min(250*Scale,ImGui.GetContentRegionAvail().X));
                        if(ImGui.BeginCombo($"##source{o.Item.Id}-{o.Target.Id}",LabelSource(o.From)))
                        {
                            foreach(var cell in sources.Where(c=>c.Key!="bag"))
                                if(ImGui.Selectable(LabelSource(cell),cell==o.From))
                                {
                                    var other=all.FirstOrDefault(x=>x.From==cell);
                                    if(other!=null)cabinetSources[(other.Item.Id,other.Target.Id)]=o.From;
                                    cabinetSources[(o.Item.Id,o.Target.Id)]=cell;changed=true;
                                }
                            ImGui.EndCombo();
                        }
                        Flow(260*Scale);Hint($"本次选 {all.Count(x=>x.Item.Id==o.Item.Id)} / {sources.Length} 个 · 本行取 1 个");
                    }
                    ImGui.TextWrapped("收纳    "+string.Join("、",o.Outputs.Select(x=>x.Name)));
                }
                if(o.Source.Box && !o.Source.ByJob && o.Source.Known>o.Outputs.Length)
                    ImGui.TextColored(Amber,$"其余 {o.Source.Known-o.Outputs.Length} 件留在身上。");
            }
        }
        ImGui.EndChild();
        if(changed){ReviewCabinet(scope);return;}
        int unresolved=picks.Count(r=>cabinetChoices[r.Advice.Id].Count==0);
        if(unresolved>0){ImGui.TextColored(Amber,$"还有 {unresolved} 个职业箱待选择。选好后自动重新规划，或返回取消勾选。");return;}
        if(count==0)
        {
            if(worn.Length==0)Hint("没有可直接收纳的装备，请返回修改。");
            else Hint("如果已手动修理，点击上方「重新规划」即可重新核对。");
            return;
        }
        ImGui.TextWrapped("未开箱时发现已收录会跳过整箱。耐久不足的装备留在原位，列入待修清单。开箱不可撤销，收纳重置精炼度并移除队徽。切换套装后不自动换回。");
        if(!CabinetCurrent(review)){Hint("确认过期、路线或收录状态变化，请重新规划。");return;}
        if(!Affordable(review.Trip)){Hint("请返回调整传送预算。");return;}
        if(cabinetProblem!=""){ImGui.TextWrapped(cabinetProblem);return;}
        string fee=review.Trip.Hops.Any(h=>h.Paid)?$"，传送上限 {review.Trip.Limit} 金币":"";
        ImGui.Checkbox($"同意按清单取件、开箱 {boxes} 个、收纳最多 {count} 件{fee}，本批不再逐件确认",ref cabinetConsent);
        long age=Environment.TickCount64-review.Started;
        ImGui.BeginDisabled(!cabinetConsent || age<1000);
        if(Primary("统一确认并执行"))
        {
            try{StartCabinet(review,scope);}
            catch(Exception ex){cabinetConsent=false;cabinetProblem=ex.Message;}
        }
        ImGui.EndDisabled();
        Same();ImGui.TextDisabled($"{60-age/1000} 秒内确认 · 批量仅限普通品质");
    }
}
