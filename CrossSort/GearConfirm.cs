using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record GearPick(GearAdvice Source,GearUse Target,GearLeve? Task)
    {
        public bool Early;
    }
    private GearPick? gearPending;
    private GearPick? inspectedGear;
    private long nextGearCheck;
    private string gearBlock="";

    private bool CanStartGear(GearPick pick,GearOrder order)
    {
        long now=Environment.TickCount64;
        if(!ReferenceEquals(inspectedGear,pick) || now>=nextGearCheck)
        {
            inspectedGear=pick;nextGearCheck=now+750;
            try{CheckGearStart(order,false);gearBlock="";}
            catch(InvalidOperationException ex){gearBlock=ex.Message;}
            catch(Exception){gearBlock="无法核对角色库存或插件接口。";}
        }
        if(gearBlock=="")return true;
        ImGui.TextColored(Amber,gearBlock);
        return false;
    }

    private void DrawGearConfirm(GearPick pick,List<Store> scope)
    {
        if(Button("返回清单")){gearPending=null;return;}
        Same();ImGui.TextColored(Gold,pick.Task==null?"确认收纳":"确认交纳一份理符");
        if(ImGui.BeginChild("##gearOrder",Vector2.Zero,true))
        {
            try
            {
                var source=pick.Source;
                StockIcon(source.Id);ImGui.TextColored(Gold,Name(source.Id));
                if(!demo && pick.Task==null && source.ByJob && PickOpener(source,pick.Target.Id) is {} next)
                {
                    pick=new(source,next,null);gearPending=pick;singleTravelConsent=false;
                }
                var dest=pick.Task==null?null:DeliveryTarget(pick.Task);
                var order=GearOrder.Create(source,pick.Target,pick.Task,dest,scope);
                ImGui.TextWrapped($"从{SpaceLabel(order.From.Key)}取用 1 件 · {order.Item.Grade}"+
                    (order.Pickup!=null && order.From.Key!="bird"?"    请先在雇员铃附近开始":""));
                if(source.Box)
                {
                    ImGui.TextColored(Amber,"消耗 1 个箱子，开箱后无法撤销。");
                    if(source.ByJob)ImGui.TextWrapped("开箱职业    "+pick.Target.OpeningJob);
                    else ImGui.TextWrapped("整套开箱，只处理下列装备。其他产物保留。");
                }
                ImGui.Separator();
                foreach(var item in order.Outputs)
                {
                    StockIcon(item.Id);ImGui.Text(item.Name);
                    Same();ImGui.TextColored(Aqua,pick.Task==null?"→ 收藏柜":"→ "+pick.Task.Name);
                }
                ImGui.Separator();
                if(pick.Task is {} task)
                {
                    var area=data.GetExcelSheet<TerritoryType>().GetRow(dest!.Territory).PlaceName.Value.Name.ToString();
                    ImGui.TextWrapped($"交纳职业    {task.Crafter}    收货人    {area} · {dest.Name}");
                    ImGui.TextWrapped("仅交已接取的这一份，交纳后装备会消失。临时借用 DR 的跳过对话、递交物品和确认任务结果，结束时恢复。期间请勿与其他 NPC 交互。");
                }
                else ImGui.TextWrapped("到达收藏柜后核对收录状态。收纳会重置精炼度，已染色、投影或镶嵌的装备受保护。");
                if(source.ByJob || pick.Task!=null)
                    ImGui.TextWrapped("需要换职业时自动穿上对应职业的首个有效套装，完成后保留当前职业。");
                var path=demo?GearNavigation.Manual:AvailablePath();
                ImGui.TextDisabled("当前可用    "+GearNavNames[(int)path]);
                if(!demo && pick.Task==null)
                {
                    Hint(CabinetSummary());
                    if(source.Box && CachedBox(order))
                        ImGui.Checkbox("仅本次按登录后实读记录开箱，到柜免预查（可能重复开箱）",ref pick.Early);
                    else if(source.Box){pick.Early=false;Hint("先开柜核对收录，再开箱。");}
                    if(order.Outputs.Any(u=>KnownCabinet(u)==true))
                        throw new InvalidOperationException("已收录或含已收录部件，不安排取件和传送。");
                }
                bool routeOk=demo || SingleTripReview(pick,dest);
                ImGui.TextColored(Amber,"准备阶段可取件、移动及换装。开箱、交纳或收纳前会再次确认。");
                if(demo)Hint("示例模式仅预览。");
                else if(requiresRead && order.Pickup!=null)Hint("请刷新库存，再开始取件。");
                else
                {
                    if(CanStartGear(pick,order) && routeOk && Primary(source.Box?"准备开箱":pick.Task==null?"准备收纳":"准备交纳"))
                    {
                        StartGear(order,singleTrip,pick.Early);
                        gearPending=null;
                    }
                }
            }
            catch(InvalidOperationException ex){ImGui.TextColored(Amber,ex.Message);}
            catch(Exception ex){ImGui.TextWrapped("无法核对装备或依赖。"+ex.Message);}
        }
        ImGui.EndChild();
    }

    private void DrawGearApproval(GearJob job,GearApproval review)
    {
        long now=Environment.TickCount64;
        int seconds=(int)Math.Max(0,(review.Expires-now+999)/1000);
        var action=review.Action;
        var order=job.Order;
        bool box=action==GearAction.Open,store=action==GearAction.Store;
        var title=box?"开箱":store?"存入收藏柜":"交纳理符";
        ImGui.TextColored(Amber,$"二次确认 · {title}    {seconds} 秒后取消");
        ImGui.Separator();
        ImGui.TextWrapped($"当前职业    {CurrentJob()}    ·    来源    {SpaceLabel(order.From.Key)}");
        if(box)ImGui.TextWrapped(order.Leve==null?"后续去向    收藏柜":"后续去向    "+order.Leve.Name+" · "+order.Destination!.Name);
        if(job.Opened)ImGui.TextWrapped("箱子已使用。取消本次操作会保留已开出的装备。");
        foreach(var piece in review.Pieces)
        {
            StockIcon(piece.Id);
            ImGui.TextWrapped($"{Name(piece.Id)}    {(piece.Hq?"HQ":"NQ")} ×1"+
                (store && CabinetDurability.NeedsRepair(piece.Condition)?"    耐久不足，跳过":"")+
                (piece.Bond>0?$"    精炼度 {piece.Bond/100f:0.##}%":""));
        }
        ImGui.Separator();
        if(box)
        {
            if(job.CacheOpening)ImGui.TextWrapped("本次依据登录后实读记录开箱。若实况已收录，装备留在身上，箱子无法还原。");
            ImGui.TextWrapped("预期产物    "+string.Join("、",order.Outputs.Select(x=>x.Name)));
            ImGui.TextWrapped("本次只开一个箱子，消耗后无法还原。核对实际产物后还需确认去向。");
        }
        else if(store)
            ImGui.TextWrapped($"以上 {review.Pieces.Length} 件中，满耐久装备会存入收藏柜并重置精炼度，耐久不足的留在原位，中途停止不会恢复已收纳的装备。");
        else
        {
            ImGui.TextWrapped(order.Leve!.Name+"    →    "+order.Destination!.Name);
            ImGui.TextWrapped("交纳后装备永久消耗。确认后将启用 DR 递交，请勿同时操作其他任务。");
        }
        ImGui.Separator();
        ImGui.Checkbox(box?"我确认消耗这个箱子":store?"我确认收纳以上全部装备并重置精炼度":"我确认消耗这件装备",ref review.Acknowledged);
        if(Button("取消并停止")){EndGear("已取消，未执行待确认操作。");return;}
        Same();
        ImGui.BeginDisabled(!review.CanConfirm(now));
        if(Primary("确认"+title) && review.Confirm(now))
        {
            job.Message="正在复核，准备"+title;
            job.Next=0;
        }
        ImGui.EndDisabled();
    }

    private void DrawGearRun(GearJob job)
    {
        ImGui.SetNextWindowSize(new Vector2(450*Scale,0),ImGuiCond.Always);
        bool show=ImGui.Begin("跨仓整理 · 装备处理###CrossSortGear",ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse);
        try
        {
            if(!show)return;
            if(job.Approval is {Approved:false} review){DrawGearApproval(job,review);return;}
            if(job.Dresser is {} dresser)
            {
                var transfer=dresser.Transfer;
                ImGui.TextColored(Aqua,$"投影台转存 · 第 {transfer.Wave} 批    累计取出 {transfer.Index}/{transfer.Count} 件    已收纳 {dresser.Deposited.Count} 件");
                if(dresser.Phase==DresserPhase.Deposit && job.Storage is {} cabinet)
                    ImGui.TextColored(Gold,$"本批收纳 {cabinet.Index+1}/{cabinet.Plan.Lines.Length}    "+Name(job.Order.Item.Id));
                else if(dresser.Phase==DresserPhase.Restore)
                    ImGui.TextColored(Gold,$"本批已取 {transfer.Index-transfer.WaveStart}/{transfer.WaveEnd-transfer.WaveStart} 件");
                ImGui.TextWrapped(job.Message);
                Hint($"待修 {dresser.Deferred.Count} 件    已收录跳过 {dresser.Skipped.Count} 件    停止不会撤回已发出的请求。");
                if(Primary("停止处理"))EndGear("用户停止。");
                return;
            }
            if(job.Storage is {} batch)
            {
                int line=batch.Depositing?batch.Index+1:Math.Min(batch.Plan.Lines.Length,batch.OpenIndex+(job.Opened?0:1));
                if(batch.RoundCount>1)
                {
                    ImGui.TextColored(Gold,$"第 {batch.Round} / {batch.RoundCount} 轮    {SpaceLabel(job.Order.From.Key)}");
                    if(job.Order.Source.ByJob)ImGui.TextWrapped($"{job.Order.Target.OpeningJob} → {job.Order.Target.Name}");
                }
                ImGui.TextColored(Aqua,$"批量收藏 {line}/{batch.Plan.Lines.Length}    已存 {batch.Stored+job.Confirmed} 件    跳过 {batch.Skipped} 项");
                if(batch.PendingCount>0)
                    ImGui.TextColored(Gold,$"第 {batch.Wave} 批    "+(batch.Depositing?"统一收纳":$"已开 {batch.PendingCount} 箱")+
                        $"    待处理 {batch.PendingPieces-job.Stored} 件");
            }
            if(job.Sequence is {} queue)
                ImGui.TextColored(Aqua,$"批量理符 {queue.Index+1}/{queue.Plan.Lines.Length}    已耗 {queue.Spent}/{queue.Plan.Spend} 额度");
            if(job.Repair is {} repair)
                ImGui.TextColored(Gold,repair.Phase==RepairPhase.Return?$"已修理 {repair.Index} 件，准备收纳":$"修理 {repair.Index+1}/{repair.Review.Lines.Length}   {Name(repair.Current.Piece.Id)}");
            else ImGui.TextColored(Gold,Name((job.WalkingBox??job).Order.Item.Id));
            ImGui.TextWrapped(job.Message);
            if(job.Reopen is {} watch && job.Step is GearStep.Reopen or GearStep.LoadCabinet)
            {
                long remaining=Math.Max(0,(job.Deadline-Environment.TickCount64+999)/1000);
                ImGui.TextColored(Aqua,$"开箱已完成    等待上限剩余 {remaining} 秒    开柜请求 {watch.Attempts}/2");
            }
            if(job.Trip is {} trip && trip.Hops.Any(x=>x.Paid))
                Hint($"传送已计入预算 {trip.Committed} / {trip.Limit} 金币");
            if(job.Repair!=null)Hint("只处理已确认的装备，每件核对耐久后继续。");
            else if(job.Order.Leve==null)Hint($"已收纳 {job.Confirmed} / {job.Order.Outputs.Length} 件    待修 {(job.Storage?.Deferred??0)+job.Deferred} 件");
            else Hint(job.Order.Leve.Name+" · "+job.Order.Destination!.Name);
            if(Primary("停止处理"))EndGear("用户停止。");
        }
        finally{ImGui.End();}
    }
}
