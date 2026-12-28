using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record CapacityTrial(Plan Source,CapacityChange Change,Plan Result);
    private CapacityTrial? capacityTrial;
    private int capacityChoice;

    private string ChangeLabel(CapacityChange change)=>change.Action switch
    {
        CapacityAction.AllowBag=>"取消此物品的「不放入背包」，保留原首选仓",
        CapacityAction.AllowGroup=>$"允许「{settings.GroupName(change.Group)}」放入{SpaceLabel(change.Key)}",
        CapacityAction.PreferItem=>$"此物品优先存入{SpaceLabel(change.Key)}（替换原首选）",
        _=>$"关闭{SpaceLabel(change.Key)}整仓的「只收指定组」"
    };

    private void DrawCapacityBlock(CapacityBlock block)
    {
        var item=block.Item;
        ImGui.TextColored(Amber,"首个受阻物品");
        ImGui.TextWrapped($"{Name(item.Id)}  {item.Grade}  ·  剩余 {block.Unplaced} 个，每格最多 {item.Limit} 个，还需 {block.Slots} 格。");
        if(block.Changes.Count!=0)DrawCapacityTrial(block);
        ImGui.Separator();
        Text("空格数    当前 → 试排受阻时");
        foreach(var row in block.Rows)
        {
            string why=row.Reason switch
            {
                CapacityReason.NoBag=>"此物品不放入背包",
                CapacityReason.Transit=>"空格仅供中转",
                CapacityReason.OriginalOnly=>"只保留背包原有余量",
                CapacityReason.Excluded=>"此分类已排除该仓",
                CapacityReason.Strict=>"只收指定组",
                _=>"无可用仓位"
            };
            int current=plan.Result[row.Key].Count(x=>x==null);
            ImGui.TextWrapped($"{SpaceLabel(row.Key)}  ·  {current} → {row.Free} 格    {why}");
        }
        ImGui.Separator();
        if(block.Changes.Count==0)ImGui.TextWrapped("可扩大整理范围或腾出仓位，再查看预览。物品仍在原位。");
    }

    private void DrawCapacityTrial(CapacityBlock block)
    {
        ImGui.Separator();
        bool ready=!dirty && !Running && !requiresRead && error=="" && !MissingScope;
        if(!ready){ImGui.TextWrapped("请先更新库存预览。");return;}
        var chosen=block.Changes[capacityChoice];
        ImGui.SetNextItemWidth(-1);
        if(ImGui.BeginCombo("##capacity",ChangeLabel(chosen)))
        {
            for(int i=0;i<block.Changes.Count;i++)
                if(ImGui.Selectable(ChangeLabel(block.Changes[i])+"##"+i,i==capacityChoice))
                {
                    capacityChoice=i;chosen=block.Changes[i];capacityTrial=null;
                }
            ImGui.EndCombo();
        }
        if(Button("试算"))capacityTrial=new(plan,chosen,CrossPlan(PreviewScope(),proposal:chosen.Trial(settings)));
        Same();ImGui.TextWrapped("不保存，不移动物品");
        if(capacityTrial is not {} trial || !ReferenceEquals(trial.Source,plan) || chosen!=trial.Change)return;
        ImGui.TextWrapped("试算 · "+ChangeLabel(trial.Change));
        var result=trial.Result;
        if(result.Block is {} next)
            ImGui.TextWrapped($"仍无法分配。「{Name(next.Item.Id)}」{next.Item.Grade} 还需 {next.Slots} 格。");
        else if(!result.WarehouseSort && result.Deposits==null)
            ImGui.TextWrapped(result.Warnings.FirstOrDefault()??"试算未完成，未更改规则。");
        else
        {
            Hint($"可完成分配 · 背包预计空 {result.Result["bag"].Count(x=>x==null)} 格");
            var placed=result.Result.Select(p=>(p.Key,Count:p.Value.OfType<Stack>()
                .Where(x=>x.Id==block.Item.Id && x.Hq==block.Item.Hq).Sum(x=>x.Count))).Where(p=>p.Count>0);
            ImGui.TextWrapped("预计去向 · "+string.Join("，",placed.Select(p=>$"{SpaceLabel(p.Key)} ×{p.Count}")));
            ImGui.TextWrapped(demo?"示例仅供试算。":"采用后保存该规则并更新预览。开始整理时另行核对中转空间。");
            if(!demo && Primary("采用此规则"))
            {
                trial.Change.Apply(settings);capacityTrial=null;showWarnings=false;Change();
            }
        }
    }
}
