using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool sortDialog,sortReadFirst;
    private bool fastSort;
    private bool autoRecover=true;
    private int batchWidth=3;
    private static readonly int[] BatchWidths=[1,2,3,4,5];
    private static void BatchSize(ref int width)
    {
        Same();Text("每批");
        foreach(int n in BatchWidths)
        {
            Same();
            if(Button(n.ToString(),width==n))width=n;
        }
        Same();Text("步");
    }
    private string sortIssue="";
    private Task<Schedule>? planning;
    private Plan? frozen;
    private HashSet<uint>? restockIds;
    private bool LocalFreePlan=>section==0 && plan.Goal is {FreeSlots:>0} && plan.Result.Count==1 &&
        plan.Inbound!=null && plan.Inbound.All(m=>m.Remote==null);

    private void PrepareSort(Plan? mergeOnly=null)
    {
        mergeReview=mergeOnly;
        LoadSpeedDefaults();
        sortDialog=true;sortIssue="";planning=null;sortReadFirst=false;frozen=plan;
        restockIds=section==6?supplyTree.Needs.Keys.ToHashSet():null;
        if(dirty || (plannedLocal=="supplies")!=(section==6) || IsCrossMode && (plannedQuick!=quickMode || plannedTarget!=sortTarget)){sortIssue="预览正在更新，请稍后重试。";return;}
        if(section==6 && settings.Targets.Count==0){sortIssue="先搜索成品并点击「加入自动备料」。";return;}
        if(demo){sortIssue="示例只支持预览。返回角色库存后可以开始整理。";return;}
        if(character==0 || error!=""){sortIssue="角色库存尚未就绪。";return;}
        if(BagOnlyPreview && (!stores.ContainsKey("bag") || !Ordered("bag") || BellOpen()))
        {sortIssue="请退出雇员铃，打开角色背包并刷新背包预览。";return;}
        if(RetainerOnlyPreview && (plannedLocal!=view || !roster.ContainsKey(view) || !Included(view) ||
            !stores.ContainsKey(view) || !stores.ContainsKey("bag") || !Ordered(view) || !Ordered("bag")))
        {sortIssue="请先读取该雇员物品栏和背包的显示格位。";return;}
        bool localFree=mergeOnly==null && LocalFreePlan;
        if(!BagOnlyPreview && !RetainerOnlyPreview && (requiresRead || (section==6?MissingLive:MissingScope && !localFree)))
        {
            sortIssue="所选库存还未完整读取。请先读取并核对预览，再开始整理。";sortReadFirst=true;return;
        }
        if(!BagOnlyPreview && !RetainerOnlyPreview && section!=6 && BellOpen() && !Visible("RetainerList"))
        {sortIssue="请先返回雇员名单或退出交互，再开始整理。";return;}
        var snapshot=mergeOnly??plan;
        if(mergeOnly!=null && (!IsCrossMode || snapshot.Merge==null)){sortIssue="合堆预览失效，请重新选择。";return;}
        if(snapshot.Warnings.FirstOrDefault()?.StartsWith("预览未应用")==true)
        {
            sortIssue=snapshot.Warnings[0];
            if(section==0 && snapshot.Block is {} blocked)
            {
                showWarnings=true;
                sortIssue+=$" 该物品还需 {blocked.Slots} 格。取消后可在预览里查看各仓限制。";
            }
            return;
        }
        List<Store> scope=BagOnlyPreview || localFree?[stores["bag"]]:RetainerOnlyPreview?[stores["bag"],stores[view]]:section==6?Scope():PreviewScope();
        bool forecast=!BagOnlyPreview && !RetainerOnlyPreview && section!=6 && (scope.Count>1 || mergeOnly!=null || localFree);
        if(IsCrossMode && settings.TransitOnly && snapshot.Transit==null)
        {sortIssue="背包仅供中转，请核对所选仓库并更新预览。";return;}
        if(mergeOnly==null && forecast && !settings.TransitOnly && deposits.Values.Any(p=>!ValidPick(p))){sortIssue="入库格位已变化，请在「本次入库」重新选择。";return;}
        if(scope.Any(s=>(!forecast || s.Key=="bag") && !Ordered(s.Key))){sortIssue="部分仓库尚未取得有效显示顺序，请重新读取。";sortReadFirst=true;return;}
        // Records and the submitted plan are immutable snapshots. No game services run in this worker.
        var allowed=restockIds;
        string? only=RetainerOnlyPreview?view:null;
        planning=Task.Run(()=>{
            var path=forecast?TransferPlanner.Forecast(scope,snapshot):TransferPlanner.Build(scope,snapshot);
            if(allowed!=null)Restock.Validate(path,allowed);
            if(only!=null && path.Visits.Any(v=>v.Key!=only ||
                v.Moves.Any(m=>m.From.Key!=only || m.To.Key!=only || m.Merging || m.Split!=0)))
                throw new InvalidOperationException("计划包含仓内换位以外的操作，已取消。");
            return path;
        });
    }

    private void SortConfirmation()
    {
        string popup=mergeReview!=null?"确认合堆###CrossSortConfirm":"确认整理###CrossSortConfirm";
        if(!sortDialog)return;
        if(!ImGui.IsPopupOpen(popup)) ImGui.OpenPopup(popup);
        var screen=ImGui.GetIO().DisplaySize;
        ImGui.SetNextWindowSizeConstraints(new Vector2(0,0),screen-new Vector2(16));
        ImGui.SetNextWindowSize(new Vector2(625*Scale,0),ImGuiCond.Always);
        if(!ImGui.BeginPopupModal(popup,ref sortDialog,ImGuiWindowFlags.AlwaysAutoResize))
        {
            if(!sortDialog && section==0)sortChoice.Reset();
            return;
        }
        try
        {
            if(planning!=null && (dirty || frozen!=plan))
            {sortIssue="库存或规则发生改变，请重新确认预览。";planning=null;}
            if(planning is {IsFaulted:true})
            {
                sortIssue=planning.Exception!.GetBaseException().Message;planning=null;
            }
            var path=planning is {IsCompletedSuccessfully:true}?planning.Result:null;
            if(sortIssue!="") ImGui.TextWrapped(sortIssue);
            else if(path==null) Text("正在核对物品数量、品质和中转空间…");
            else if(path.Merge is {} merge)
            {
                ImGui.TextColored(Gold,$"仅合并 {merge.Targets.Count} 项，预计省 {merge.Savings.Values.Sum()} 格。其他物品保持原位。");
                var notes=mergeReview!.Warnings;
                if(notes.Count>0)ImGui.TextColored(Amber,$"跳过 {notes.Count} 项，原因见下方列表。");
                float rows=Math.Min(7,merge.Targets.Count+notes.Count)*ImGui.GetTextLineHeightWithSpacing();
                if(ImGui.BeginChild("##mergeReview",new Vector2(0,rows+4*Scale),false))
                {
                    foreach(var (key,target) in merge.Targets)
                        Text($"{Name(key.Id)} {key.Grade}   →   {Label(target)}    省 {merge.Savings[key]} 格");
                    foreach(var note in notes)ImGui.TextColored(Amber,note);
                }
                ImGui.EndChild();
                Hint($"共 {path.Count} 步    打开雇员 {path.RetainerVisits} 次    背包最少空 {path.MinimumFree} 格");
                ImGui.TextWrapped("执行时按需核对库存，仅按以上目标合堆。请勿操作库存，已完成的移动不会自动撤回。");
                ImGui.TextDisabled(autoRecover?"中断后自动重读并续排":"中断后停止");
            }
            else if(path.Count==0)
            {
                if(restockIds!=null && plan.Warnings.Count>0)ImGui.TextWrapped("当前无可取材料。"+string.Join("，",plan.Warnings.Take(6)));
                else if(path.Quick && plan.Warnings.Count!=0)ImGui.TextWrapped(string.Join("，",plan.Warnings.Take(3)));
                else if(path.Target is {FreeSlots:>0} goal && path.Before["bag"].Count(x=>x==null)>=goal.FreeSlots)
                    Hint("背包空位已达标，无需移动。");
                else if(path.Quick)ImGui.TextWrapped("没有可直接入库的物品。"+string.Join("，",plan.Warnings.Take(3)));
                else if(path.OnDemand)Hint("按现有记录无需移动。若库存有变化，可点「刷新库存」核对。");
                else Hint("库存已符合当前预览，无需移动。");
            }
            else
            {
                if(plan.PartialSort)ImGui.TextWrapped(plan.Warnings[0]);
                else ImGui.TextColored(Gold,restockIds!=null?"只补材料 · 按全部已启用目标取缺口，拆堆余量放回原仓。":
                    path.Transit!=null?"只整理所选仓库 · 按分类分配并排好仓内顺序。":
                    path.Target is {Limits:not null}?"仅归还本次勾选的取货余量 · 保留出发前库存，按品质分别核对。":
                    path.Target is {Returns:not null}?"归还清单余量 · 其他物品不动，保留常用、备料与仍启用的清单。":
                    path.Quick?$"背包整理 · {(path.Target?.Arrange==true?"按规则排列背包":"保留原格位")} · {(path.Target?.Refill==true?"只补启用清单":"只存不取")} · 不重排其他仓库":
                    BagOnlyPreview?"只移动背包内的整堆物品，不访问雇员或鸟包。":
                    RetainerOnlyPreview?$"只在「{Label(view)}」仓内换位，背包只读。":"全面整理 · 按规则跨仓存取并排列各仓格位。");
                var steps=path.Visits.SelectMany(x=>x.Moves).ToArray();
                if(path.Target is {Returns:not null})DrawReturnDestinations(path,steps);
                if(path.Target is {Returns:null} goal)
                {
                    int added=path.Goal["bag"].OfType<Stack>().GroupBy(x=>(x.Id,x.Hq))
                        .Count(g=>g.Sum(x=>x.Count)>path.Before["bag"].OfType<Stack>().Where(x=>(x.Id,x.Hq)==g.Key).Sum(x=>x.Count));
                    ImGui.TextWrapped($"背包空格 {path.Before["bag"].Count(x=>x==null)} → {path.Goal["bag"].Count(x=>x==null)}"+
                        (goal.FreeSlots>0?$"（目标 {goal.FreeSlots} 格）":"")+"    清单补入 "+added+" 项");
                }
                if(path.Transit!=null)
                {
                    int free=path.Before["bag"].Count(x=>x==null);
                    int trips=path.PickupVisits;
                    ImGui.TextColored(Aqua,trips==0?"只在仓内移动，无需借用背包空格。":
                        $"预计分 {trips} 趟取货，最多借用 {free-path.MinimumFree} / {free} 个背包空格，原物品不动。");
                    if(trips>0 && ImGui.IsItemHovered())ImGui.SetTooltip("每次打开仓库尽量同时存取。满仓或拆堆时会预留必要空格，完成后归还。");
                    if(deposits.Count>0)Hint($"已暂停 {deposits.Count} 格指定入库，重新勾选背包后生效。");
                }
                else if(path.WarehouseSort && path.PickupVisits>1)
                    Hint($"预计分 {path.PickupVisits} 趟取货，按可用空格安排每趟存取。");
                if(path.HasDeposits)
                {
                    var marked=steps.Where(s=>s.Pick!=null).ToArray();
                    Hint(DepositPick.SelectionLabel(marked.Length)+(path.Quick?"    其余格位仅做入库":"    其余格位按原规则整理"));
                    var lines=Math.Min(3,marked.Length)*ImGui.GetTextLineHeightWithSpacing();
                    if(ImGui.BeginChild("##markedSlots",new Vector2(0,lines),false))
                        foreach(var step in marked)
                            ImGui.TextWrapped(step.Pick!.Describe(Name(step.Item.Id),Label(step.To.Key)));
                    ImGui.EndChild();
                }
                int cross=steps.Count(x=>x.From.Key!=x.To.Key);
                if(path.WarehouseSort && !path.Quick && restockIds==null)
                {
                    int saved=path.Before.Sum(k=>k.Value.Count(x=>x!=null))-path.Goal.Sum(k=>k.Value.Count(x=>x!=null));
                    string gain=saved>0?$"预计腾出 {saved} 格":saved<0?$"预计多占 {-saved} 格":"总占用不变";
                    Hint($"{ModeLabel(settings.StorageMode)}    {gain}    单品首选 {settings.ItemHomes.Count+settings.NoBagTargets.Count} 种");
                }
                Text($"共 {path.Count} 步     跨仓 {cross}     仓内 {steps.Length-cross}     背包最少空 {path.MinimumFree} 格");
                bool fromPreview=CanUsePreview(path);
                bool bellOpen=BellOpen();
                string? reuse=fromPreview?null:path.ReuseAfterCheck(bellOpen);
                int checks=path.Before.Keys.Count(k=>k is not ("bag" or "bird"));
                if(fromPreview && path.OnDemand)
                    Hint("先核对背包，按需打开雇员和鸟包。未涉及的仓库沿用原记录。");
                else if(fromPreview)
                    Hint($"沿用刚才的预览    先核对背包，按需打开仓库核对    有效期 {PreviewRead.Minutes} 分钟");
                else if(path.Before.Count>1)
                    ImGui.TextColored(Gold,"当前没有可复用的完整预览，执行前会复核所选仓库。");
                if(checks>0)
                {
                    int opens=path.ExpectedOpens(fromPreview,bellOpen);
                    Hint($"确认后预计打开雇员物品栏 {opens} 次"+(fromPreview?"    无需单独巡读":$"    含核对 {checks} 次")+
                        (reuse!=null?$"    核对后直接整理 {Label(reuse)}":""));
                    if(path.PreviousRetainerVisits>path.RetainerVisits)
                    {
                        int extra=path.Count-path.PreviousSteps;
                        ImGui.TextColored(extra>0?Amber:Aqua,
                            $"移动阶段打开雇员物品栏 {path.PreviousRetainerVisits} → {path.RetainerVisits} 次"+
                            (extra>0?$"    多移动 {extra} 步":extra<0?$"    少移动 {-extra} 步":"    步数不变"));
                    }
                }
                else if(path.SavedSteps>0)Hint($"与原方案相比    减少 {path.SavedSteps} 步");
                ImGui.Separator();
                ImGui.TextDisabled("仓库");ImGui.SameLine(144*Scale);ImGui.TextDisabled("占用格数");
                ImGui.SameLine(285*Scale);ImGui.TextDisabled("移动阶段");ImGui.SameLine(386*Scale);ImGui.TextDisabled("取出 / 存入 / 仓内");
                float height=Math.Min(6,path.Before.Count)*ImGui.GetTextLineHeightWithSpacing();
                if(ImGui.BeginChild("##checkScope",new Vector2(0,height),false))
                foreach(var (key,slots) in path.Before)
                {
                    int end=path.Goal[key].Count(x=>x!=null);
                    Text(Label(key)+(FromDisk(key)?" · 缓存":"")); ImGui.SameLine(144*Scale);
                    Text($"{slots.Count(x=>x!=null)}  →  {end} / {slots.Length} 格");
                    int local=steps.Count(m=>m.From.Key==key && m.To.Key==key);
                    int take=steps.Count(m=>m.From.Key==key && m.To.Key!=key);
                    int put=steps.Count(m=>m.To.Key==key && m.From.Key!=key);
                    int times=path.Visits.Count(v=>v.Key==key);
                    ImGui.SameLine(285*Scale);
                    if(key=="bag")ImGui.TextDisabled(path.Transit!=null?"仅中转":"随身");
                    else ImGui.TextColored(times>1?Amber:Aqua,times==0?"无需打开":$"打开 {times} 次");
                    ImGui.SameLine(386*Scale);
                    if(RetainerOnlyPreview && key=="bag")ImGui.TextDisabled("只读核对");
                    else if(local+take+put==0)ImGui.TextDisabled("无需移动");
                    else Text($"{take}    /    {put}    /    {local}");
                }
                ImGui.EndChild();
                ImGui.Separator();
                var route=path.Visits.Where(v=>v.Key!="bag").Select(v=>Label(v.Key)).ToArray();
                if(route.Length>0)
                {
                    Text("移动顺序");Same();
                    ImGui.TextWrapped(string.Join(" → ",route.Take(6))+(route.Length>6?$" … 共 {route.Length} 段":""));
                    if(ImGui.IsItemHovered())ImGui.SetTooltip(string.Join("\n",route.Chunk(5).Select(a=>string.Join(" → ",a))));
                }
                ImGui.TextDisabled($"拆堆 {steps.Count(x=>x.Split>0)}    合堆 {steps.Count(x=>x.Merging)}"+
                    (path.Target!=null?"    "+path.Target.Label:path.Quick?"    背包整理":"    跨仓物品经背包中转，循环换仓可能需要回访"));
                ImGui.TextDisabled((fastSort?$"每批最多 {batchWidth} 步":"逐步移动")+
                    (autoRecover?$"    中断后最多续排 {TransferRun.RecoveryLimit} 次":"    中断后停止"));
                if(path.Count>100) ImGui.TextColored(Amber,"本次步骤较多，可能需要数分钟或更长时间。");
                if(restockIds==null && !path.Quick && path.Before.ContainsKey("bird"))
                {
                    foreach(var id in settings.Priority.Where(i=>settings.RouteOwner(i)==i && settings.Assigned(i,"bird") && !settings.HasOverflow(i) && settings.Active(i)))
                    {
                        int total=path.Goal.Where(p=>path.Transit==null || p.Key!="bag").Sum(p=>p.Value.Count(x=>x!=null && settings.RouteOwner(x.Group)==id));
                        int placed=path.Goal["bird"].Count(x=>x!=null && settings.RouteOwner(x.Group)==id);
                        ImGui.TextColored(total==0 || placed<total?Amber:Aqua,
                            $"{settings.GroupName(id)}    鸟包 {placed} 格   其他仓库 {total-placed} 格"+(total==0?"   未命中，请检查规则":""));
                    }
                }
                if(restockIds!=null && plan.Warnings.Count>0) ImGui.TextWrapped("仅取可用部分。"+string.Join("，",plan.Warnings.Take(5)));
                else if(!plan.PartialSort && plan.Warnings.Count>0) ImGui.TextColored(Amber,$"预览中有 {plan.Warnings.Count} 条空间或数量提示，请先核对明细。");
                if(fromPreview && path.OnDemand)ImGui.TextWrapped("发现库存变化时，自动按实况重算剩余步骤。");
                else if(fromPreview)ImGui.TextWrapped(autoRecover?"打开仓库后如发现变化，会暂停并重读原范围，按当前规则重算后续排。":"已关闭自动续排，打开仓库后如发现变化会停止。");
                ImGui.TextWrapped("整理期间请勿操作背包、切换雇员或移动角色。可以随时停止，已完成的移动不会自动撤回。");
                ImGui.TextWrapped("只处理库存和格位，不出售、丢弃或分解物品。同名同品质装备按同种物品分配，不区分镶嵌和染色。");
            }
            ImGui.Separator();
            if(Button(mergeReview!=null?"返回选择":"取消"))
            {
                if(section==0)sortChoice.Reset();
                sortDialog=false;ImGui.CloseCurrentPopup();return;
            }
            Same();
            if(sortReadFirst && Button("读取并预览")){sortDialog=false;ImGui.CloseCurrentPopup();StartTour();return;}
            if(path is {Count:>0})
            {
                if(path.Merge==null && Button(restockIds==null?"查看预览":"查看材料")){sortDialog=false;ImGui.CloseCurrentPopup();if(restockIds==null && !BagOnlyPreview && !RetainerOnlyPreview)section=0;return;}
                if(path.Merge==null)Same();
                if(Primary(path.Merge!=null?"确认合堆":"确认并移动物品"))
                {
                    sortDialog=false;ImGui.CloseCurrentPopup();planning=null;
                    if(section==0)sortChoice.Reset();
                    ConfirmSort(path);
                }
            }
        }
        finally {ImGui.EndPopup();}
    }

    private void DrawReturnDestinations(Schedule path,Transfer[] steps)
    {
        // Split steps stay in the bag. Only the final outbound transfer counts.
        var sent=steps.Where(x=>x.From.Key=="bag" && x.To.Key!="bag").ToLookup(x=>(x.Item.Id,x.Item.Hq));
        var keys=path.Target?.Limits?.Keys??sent.Select(g=>g.Key);
        var height=Math.Min(5,keys.Count())*ImGui.GetTextLineHeightWithSpacing();
        if(ImGui.BeginChild("##returnDestinations",new Vector2(0,height),false))
            foreach(var key in keys)
            {
                var stores=sent[key].GroupBy(m=>m.To.Key)
                    .Select(g=>$"{Label(g.Key)} ×{g.Sum(m=>m.Item.Count):N0}");
                var destination=sent.Contains(key)?string.Join("、",stores):"留在背包";
                ImGui.TextWrapped($"{Name(key.Item1)} {(key.Item2?"HQ":"NQ")}    →    {destination}");
            }
        ImGui.EndChild();
    }

    private void DrawExecution(TransferRun job)
    {
        ImGui.SetNextWindowSizeConstraints(new Vector2(495,266)*Scale,new Vector2(1200,600)*Scale);
        ImGui.SetNextWindowSize(new Vector2(590,284)*Scale,ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowCollapsed(false,ImGuiCond.Appearing);
        bool show=ImGui.Begin(gearPickup!=null?"跨仓整理    ·    装备取件###CrossSortMoving":job.Path.Merge!=null?"跨仓整理    ·    仅合并所选###CrossSortMoving":"跨仓整理    ·    正在执行###CrossSortMoving",ref opened);
        try
        {
            if(!show)return;
            if(!opened){EndTour("窗口已关闭。");return;}
            if(Primary(gearPickup!=null?"停止取件":"停止整理")) {EndTour("用户停止。");return;}
            Same();
            int total=job.PriorConfirmed+job.Path.Count;
            if(job.Drift==PreviewDrift.Bell)ImGui.TextColored(Gold,$"雇员轮询结束，正在核对背包    已确认 {job.TotalConfirmed} 步");
            else if(job.Refreshing)ImGui.TextColored(Gold,$"{Label(job.ObservedKey)} 库存变化，正在重算    已确认 {job.TotalConfirmed} 步");
            else if(job.Recovering)ImGui.TextColored(Amber,$"自动恢复 {job.Recoveries-job.Refreshes}/{TransferRun.RecoveryLimit}    已确认 {job.TotalConfirmed} 步");
            else if(!job.Executing) Hint("执行前核对库存，尚未移动物品");
            else ImGui.TextColored(Gold,$"已确认 {job.TotalConfirmed} / {total} 步"+(job.Recoveries>0?"   ·   已重新规划":""));
            if(job.Executing && job.TotalConfirmed>=10)
            {
                double seconds=(Environment.TickCount64-job.StartedAt)/1000.0;
                if(seconds>0){Same();ImGui.TextDisabled($"平均 {job.TotalConfirmed/seconds:F1} 步/秒");}
            }
            ImGui.ProgressBar((float)job.TotalConfirmed/Math.Max(1,total),new Vector2(-1,18*Scale),"");
            if(job.Executing && !job.Done)
            {
                var visits=job.Path.Visits;
                string next=job.Visit+1<visits.Count?$"    下一站  {Label(visits[job.Visit+1].Key)}":"    最后一段";
                if(job.Path.Transit!=null)
                {
                    int take=job.Current.Moves.Count(m=>m.From.Key!="bag" && m.To.Key=="bag");
                    int store=job.Current.Moves.Count(m=>m.From.Key=="bag" && m.To.Key!="bag");
                    next=$"    取 {take} · 存 {store}"+next;
                }
                ImGui.TextColored(Gold,$"第 {job.Visit+1} / {visits.Count} 段    {Label(job.Current.Key)}    {job.Index} / {job.Current.Moves.Count} 步"+next);
            }
            if(job.Recovering)ImGui.TextDisabled(job.Path.Merge!=null?"仅按已确认的物品、品质与目标重算合堆步骤。":job.Drift==PreviewDrift.None?
                "按原范围和目标续排，恢复后逐步核对。点击停止可取消。":"发现库存变化，按原范围与分类规则重新规划。点击停止可取消。");
            else if(job.Path.Armory!=null)ImGui.TextDisabled("兵装库 · 逐件检查套装和格位");
            else
            {
                ImGui.Checkbox("批量移动",ref job.Fast);
                if(ImGui.IsItemHovered())ImGui.SetTooltip("仅控制一次发送几步独立操作。按背包空格分批中转始终自动执行。");
            }
            if(!job.Recovering && job.Fast)
            {
                BatchSize(ref job.Width);
            }
            if(gate!=null)Hint(mountStatus!=""?mountStatus:gate.Status);
            else if(tour is {} t)
            {
                string step=t.Phase==TourPhase.Inventory && job.Executing?"整理中":t.Status;
                Text(t.Current!=null?$"{t.Current.Name}    {step}    {t.ReadCount} / {t.Queue.Count}":t.WaitingForList?step:bellSession.Message);
            }
            if(gate==null && tour?.WaitingForList!=true)ImGui.TextWrapped(job.Description);
            ImGui.TextDisabled(job.Path.Transit!=null?
                "背包仅中转。请勿操作库存，中途停止可能有物品暂留背包。":
                "请勿操作游戏库存。设置从下一批生效，停止时已发送的操作仍可能完成。");
        }
        finally { ImGui.End(); }
    }
}
