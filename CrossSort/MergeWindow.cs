using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly Dictionary<MergeKey,string> mergePicks=new();
    private string mergeDefault=MergePlanner.Auto;
    private Plan? mergeEstimate,mergeReview,mergeTrial;
    private SpaceBreakdown? spaceBreakdown;
    private bool compareSpacePlan;

    private void ResetMergeSelection()
    {
        mergePicks.Clear();mergeDefault=MergePlanner.Auto;
        mergeEstimate=mergeReview=mergeTrial=null;spaceBreakdown=null;
        compareSpacePlan=false;spaceFilter="";
    }

    private void SetMergeTarget(string target,MergeKey? row=null)
    {
        if(MergeSelection.Assign(mergePicks,target,row))mergeEstimate=null;
    }

    private bool MergeDestination(string id,string? current,List<Store> scope,out string next,string? resolved=null,float width=0)
    {
        next=current??MergePlanner.Auto;
        string Caption(string k)=>k==MergePlanner.Auto?"自动":SpaceLabel(k);
        string preview=current==null?"多个目标":current==MergePlanner.Auto && resolved!=null?"自动 · "+Caption(resolved):Caption(current);
        ImGui.SetNextItemWidth(width>0?width:144*Scale);
        if(!ImGui.BeginCombo("##mergeTo"+id,preview))return false;
        try
        {
            foreach(string k in scope.Select(s=>s.Key).Where(k=>k!="bag").Prepend(MergePlanner.Auto))
                if(ImGui.Selectable(Caption(k)+"###dest"+k,current==k)){next=k;return true;}
        }
        finally {ImGui.EndCombo();}
        return false;
    }

    private void MergeToolbar(List<Store> scope,SpaceRow[] visible)
    {
        Flow("全选筛选结果");
        if(Button("全选筛选结果"))
        {
            foreach(var row in visible.Where(r=>r.Potential>0))
                mergePicks.TryAdd(new(row.Id,row.Hq),mergeDefault);
            mergeEstimate=null;
        }
        Flow("清空选择");if(Button("清空选择")){mergePicks.Clear();mergeEstimate=null;}
        Flow(235*Scale);Text("统一合并到");Same();
        if(MergeDestination("all",MergeSelection.CommonTarget(mergePicks,mergeDefault),scope,out var dest))
        {
            mergeDefault=dest;mergeTrial=null;
            SetMergeTarget(dest);
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("下拉选择会应用到所有已选行和后续勾选。右键仓库表头只改已选行。");
        if(mergePicks.Count>0)
            mergeEstimate??=MergePlanner.Build(scope,mergePicks,settings,supplyTree,deposits.Keys,Name);
        int hidden=mergePicks.Count-visible.Count(r=>mergePicks.ContainsKey(new(r.Id,r.Hq)));
        if(hidden>0)ImGui.TextColored(Amber,$"已选项中有 {hidden} 项被搜索条件隐藏。");
    }

    private void SpaceActions()
    {
        if(activityPage!=0)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(journalNotice!=""?journalNotice:activityPage==1?"只记录本角色的已核实移动和已观察变化":"建议仅供选择，存取前按实际库存核对");
            RightButtons("刷新库存");
            if(Button("刷新库存"))StartTour();
            return;
        }
        if(valuePage)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(marketStatus!=""?marketStatus:"仅计近期成交或手动价，未扣税费。点击物品查看配方和定价。");
            RightButtons("刷新库存","更新报价");
            if(Button("刷新库存")){StartTour();return;}
            Same();
            var warehouse=values.FirstOrDefault(v=>v.Key==valueKey)??values.FirstOrDefault();
            if(warehouse!=null && !dirty)QueryButton(warehouse.Rows.Select(r=>r.Id),"更新报价",true);
            return;
        }
        bool missing=MissingScope || requiresRead || dirty || error!="";
        int count=mergeEstimate?.Merge?.Targets.Count??0;
        ImGui.AlignTextToFramePadding();
        if(compareSpacePlan)ImGui.TextDisabled("点击物品名可返回整理预览定位");
        else if(missing)ImGui.TextColored(Amber,"等待完整库存");
        else if(mergePicks.Count==0)ImGui.TextDisabled("勾选想合并的物品，其他物品保持原位");
        else
        {
            Hint($"已选 {mergePicks.Count} 项    可合并 {count} 项");
            if(mergePicks.Count>count){Same();ImGui.TextColored(Amber,$"跳过 {mergePicks.Count-count} 项");}
        }
        string action=compareSpacePlan?"查看整理预览":"合并所选";
        RightButtons("刷新库存",action);
        if(Button("刷新库存")){StartTour();return;}
        Same();
        if(compareSpacePlan){if(Button(action))Navigate(0);return;}
        ImGui.BeginDisabled(count==0 || missing || demo);
        if(Primary(action) && count>0 && !missing && !demo && mergeEstimate!=null)PrepareSort(mergeEstimate);
        ImGui.EndDisabled();
    }
}
