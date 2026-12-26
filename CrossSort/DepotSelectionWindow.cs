using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly DepotSelection depotSelection=new();
    private DepotBatch? depotBatch;
    private bool modifiedDepotPress;

    private void ClearDepotSelection()
    {
        depotSelection.Clear();
        movingGroup=0;draggingGroup=false;modifiedDepotPress=false;depotBatch=null;
    }

    private void DepotSelectionBar()
    {
        // Reserve the same space during a drag so the cards don't jump when
        // the selection changes between mouse-down and mouse-up.
        Flow(Math.Max(ImGui.CalcTextSize("已选 1 组 · Ctrl 多选").X,
            ImGui.CalcTextSize($"批量设置 {settings.Priority.Count} 组").X+2*ImGui.GetStyle().FramePadding.X)
            +ImGui.CalcTextSize("清空").X+2*ImGui.GetStyle().FramePadding.X+ImGui.GetStyle().ItemSpacing.X);
        if(depotSelection.Count==0)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("Ctrl 多选   Shift 连选");
            return;
        }
        if(depotSelection.Count==1)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Gold,"已选 1 组 · Ctrl 多选");
        }
        else if(Button($"批量设置 {depotSelection.Count} 组###bulkRoutes"))ImGui.OpenPopup("depotBulk");
        if(ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            foreach(int id in depotSelection.Ids.Take(10))Text(settings.GroupPath(id));
            if(depotSelection.Count>10)ImGui.TextDisabled($"另有 {depotSelection.Count-10} 组");
            ImGui.EndTooltip();
        }
        Same();if(ImGui.SmallButton("清空##depot"))ClearDepotSelection();
        if(ImGui.BeginPopup("depotBulk")){DepotBatchMenu();ImGui.EndPopup();}
    }

    private void DepotBatchMenu()
    {
        var restore=depotSelection.Plan(settings,null);
        ImGui.TextColored(Gold,$"已选 {depotSelection.Count} 组");
        ImGui.TextDisabled("更换首选仓库，保留独立备用仓");
        foreach(var key in LookupKeys().Prepend("bag").Append("bird"))
        {
            var change=depotSelection.Plan(settings,key);
            ImGui.BeginDisabled(change.Changes==0);
            if(ImGui.MenuItem(Label(key)+(SortsStore(key)?"":"（未参与）")+"###batch"+key))
                depotBatch=change;
            ImGui.EndDisabled();
            if(ImGui.IsItemHovered())ImGui.SetTooltip(DescribeBatch(change));
        }
        ImGui.Separator();
        ImGui.BeginDisabled(restore.Changes==0);
        if(ImGui.MenuItem($"恢复跟随上级  {restore.Changes} 组"))depotBatch=restore;
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered())ImGui.SetTooltip("仅清除所选子组的独立去向和备用仓，顶层分类保持原设置。");
        var automatic=depotSelection.Plan(settings,"auto");
        ImGui.BeginDisabled(automatic.Changes==0);
        if(ImGui.MenuItem("改为自动分配"))depotBatch=automatic;
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered())ImGui.SetTooltip("清除所选组的首选与备用仓，仍跟随所选上级的子组保持继承。");
        if(ImGui.MenuItem("取消选择"))ClearDepotSelection();
    }

    private string DescribeBatch(DepotBatch batch)
    {
        var parts=new List<string>();
        if(batch.Assign.Count!=0)
            parts.Add(batch.Target=="auto"?$"{batch.Assign.Count} 组自动分配":$"{batch.Assign.Count} 组首选 {Label(batch.Target!)}");
        if(batch.Follow.Count!=0)parts.Add($"{batch.Follow.Count} 组恢复跟随");
        if(batch.Inherited!=0)parts.Add($"{batch.Inherited} 组随所选上级");
        return string.Join("   ·   ",parts);
    }
}
