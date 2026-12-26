using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool CanPickBox(GearAdvice a)=>!demo && a.Box && a.Uses.Any(u=>u.Leves.Any(BatchEligible));

    private void LeveToolbar()
    {
        ImGui.TextColored(Aqua,$"可用额度 {Allowances()}");
        if(keepAllowances>0){Same();ImGui.TextDisabled($"预留 {keepAllowances}");}
        Same();WikiButton("理符 Wiki","https://ff14.huijiwiki.com/wiki/LeveList");
    }

    private void LeveCheckbox(GearAdvice a)
    {
        if(!CanPickBox(a))return;
        bool selected=leveChoices.ContainsKey(a.Id);
        if(ImGui.Checkbox("##leveBox",ref selected))
        {
            if(selected){leveChoices[a.Id]=0;gearSelected=a.Id;}
            else leveChoices.Remove(a.Id);
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("加入理符清单，每个箱子只选一个去向。");
        Same();
    }

    private void PickTask(GearAdvice a,GearLeve task)
    {
        bool active=leveChoices.TryGetValue(a.Id,out uint id) && id==task.Id;
        if(Button(active?"已指定 · 恢复推荐":"指定此理符",active))
            leveChoices[a.Id]=active?0:task.Id;
        Same();ImGui.TextDisabled(Accepted(task.Id)?"已接取 · 不扣额度":"可自动接取 · 1 额度");
    }

    private void DrawLeveReview(LeveBatch batch,List<Store> scope)
    {
        if(Button("返回修改")){levePreview=null;leveConsent=false;return;}
        Same();if(Button("重新规划")){ReviewLeves(scope);return;}
        Flow(485*Scale);ImGui.TextColored(Gold,$"共 {batch.Lines.Length} 个箱子    已接 {batch.Lines.Count(x=>x.Accepted)}    新接 {batch.Spend}    额度 {batch.Allowances} → {batch.Allowances-batch.Spend}    预留 {batch.Reserve}");
        if(ImGui.BeginChild("##leveReview",new Vector2(0,Math.Max(130*Scale,ImGui.GetContentRegionAvail().Y-154*Scale)),true))
        {
            if(leveTrip!=null)ShowTravelPlan(leveTrip);
            ImGui.Separator();
            int i=0;
            foreach(var line in batch.Lines)
            {
                var order=line.Order;
                ImGui.PushID(++i);
                StockIcon(order.Item.Id);
                ImGui.TextColored(Gold,$"{i}. {Name(order.Item.Id)}    ·    {SpaceLabel(order.From.Key)}");
                Same();ImGui.TextColored(Aqua,line.Accepted?"已接取":"接取 · "+line.Issuer!.Name+"  −1");
                ImGui.TextWrapped($"{line.Task.Issuer}    {line.Task.Name}    {line.Task.Crafter} Lv.{line.Task.Level}");
                ImGui.TextWrapped($"{order.Target.OpeningJob??"当前职业"}开箱  →  {order.Target.Name} NQ ×1  →  {order.Destination!.Name}");
                ImGui.Separator();ImGui.PopID();
            }
            if(batch.Skipped.Length>0)ImGui.TextColored(Amber,$"未安排 {batch.Skipped.Length} 项 · 不取件、不开箱");
            foreach(string why in batch.Skipped)ImGui.TextWrapped(why);
        }
        ImGui.EndChild();
        if(batch.Lines.Length==0){Hint("当前没有可执行的理符。请调整勾选或预留额度。");return;}
        long elapsed=Environment.TickCount64-leveReviewAt;
        bool stale=leveTrip==null || !leveTrip.Current(client.TerritoryType,settings) || elapsed>=60000 || Allowances()!=batch.Allowances || leveOwner!=character;
        ImGui.TextWrapped("按清单取件、传送、换装、接取、开箱并通过 DR 交纳。消耗不可撤销，期间请勿操作其他任务。");
        if(leveTrip!=null && !Affordable(leveTrip)){Hint("请返回调整传送预算后重新规划。");return;}
        string travel=leveTrip?.Hops.Any(x=>x.Paid)==true?$"及最多 {leveTrip.Limit} 金币":"";
        if(stale || leveProblem!="")ImGui.TextColored(Amber,stale?"确认过期、地图或额度变化，请重新规划。":leveProblem);
        else
        {
            ImGui.Checkbox($"同意执行 {batch.Lines.Length} 项，消耗 {batch.Spend} 额度{travel}，本批不再逐件确认",ref leveConsent);
            ImGui.BeginDisabled(!leveConsent || elapsed<1000);
            if(Primary("统一确认并执行"))
            {
                try{StartLeves(batch,scope);}
                catch(Exception ex){leveConsent=false;leveProblem=ex.Message;}
            }
            ImGui.EndDisabled();
            Same();ImGui.TextDisabled($"{60-elapsed/1000} 秒内确认 · 任何不符即停止");
        }
    }
}
