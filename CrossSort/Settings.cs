using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private string favoriteFilter="";
    private enum BagList { Favorites, NoBag, Once }
    private BagList bagList;
    private void OpenFavorites()
    {
        if(view!="bag"){page=0;focusSlot=-1;focus=0;selected.Clear();bagSelection.Clear();}
        section=2;view="bag";favoriteFilter="";bagList=BagList.Favorites;
    }
    private void Favorites()
    {
        var bag=stores["bag"].Slots;
        var goal=plan.Result.GetValueOrDefault("bag")??bag;
        page=Math.Clamp(page,0,3);
        bool stack=ImGui.GetContentRegionAvail().X<696*Scale;
        float h=stack?360*Scale:Math.Max(420*Scale,ImGui.GetContentRegionAvail().Y-2*Scale);
        float size=Math.Clamp(Math.Min((ImGui.GetContentRegionAvail().X-533*Scale)/5,(h-111*Scale)/7),34*Scale,56*Scale);
        if(Panel("##favoriteBag",stack?0:size*5+46*Scale,h))
        {
            ImGui.TextColored(Gold,$"当前背包    {bag.Count(x=>x!=null)} / {bag.Length}");
            for(int p=0;p<4;p++)
            {
                if(p>0)Same();
                if(Button($" {p+1} ",page==p))page=p;
            }
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing,new Vector2(3)*Scale);
            Grid(bag,goal,false,size);
            ImGui.PopStyleVar();
            ImGui.TextWrapped("Shift + 左键加入常用，Ctrl + 左键多选。「仓」表示不放入背包。");
        }
        EndPanel();if(!stack)Same();
        if(Panel("##favoriteRules",0,stack?Math.Max(326*Scale,ImGui.GetContentRegionAvail().Y):h))
        {
            if(settings.TransitOnly)Hint("背包仅中转 · 重新勾选背包后恢复入库和补充");
            else if(bagList!=BagList.Once && bagSelection.Count>0)DepositTargets();
            if(focus!=0 && bagList!=BagList.Once)
            {
                Inspector();
                if(ImGui.SmallButton("取消选择")){focus=0;selected.Clear();bagSelection.Clear();focusSlot=-1;}
                ImGui.Separator();
            }
            if(ViewTab($"留在背包 {settings.Rules.Count}",bagList==BagList.Favorites))bagList=BagList.Favorites;
            Same();if(ViewTab($"不放入背包 {settings.NoBag.Count}",bagList==BagList.NoBag))bagList=BagList.NoBag;
            Same();if(ViewTab(DepositPick.SelectionLabel(deposits.Count),bagList==BagList.Once))bagList=BagList.Once;
            ImGui.SetNextItemWidth(170*Scale);
            ImGui.InputTextWithHint("##favoriteSearch","物品名或 ID",ref favoriteFilter,64);
            if(favoriteFilter!=""){Same();if(ImGui.SmallButton("清除搜索"))favoriteFilter="";}
            if(bagList==BagList.Favorites && settings.Rules.Count==0)ImGui.TextWrapped("选择背包物品设置保留数量、品质和位置。");
            if(bagList==BagList.NoBag)ImGui.TextWrapped("每次跨仓整理优先存入所选仓库。放不下的部分自动转存，不留在背包。");
            if(ImGui.BeginChild("##rules"+bagList,new Vector2(0,Math.Max(140*Scale,ImGui.GetContentRegionAvail().Y)),false))
            {
                if(bagList==BagList.Once)DepositList(bag);
                else if(bagList==BagList.NoBag)
                {
                    foreach(var id in settings.NoBag.OrderBy(Name).ToArray())
                    {
                        string name=Name(id);
                        if(!name.Contains(favoriteFilter,StringComparison.OrdinalIgnoreCase) && !id.ToString().Contains(favoriteFilter))continue;
                        ImGui.PushID((int)id);
                        if(ImGui.SmallButton("恢复自动"))MarkNoBag([id],false);
                        Same();NoBagCombo([id],"##preferred");
                        Same();StockIcon(id,"noBag");
                        int total=bag.OfType<Stack>().Where(x=>x.Id==id).Sum(x=>x.Count);
                        if(ImGui.Selectable($"{name}    背包 ×{total}###noBag",selected.Contains(id)))
                        {
                            int slot=Array.FindIndex(bag,x=>x?.Id==id);
                            Select(id,slot,ImGui.GetIO().KeyCtrl);
                            if(slot>=0)page=slot/35;
                        }
                        ItemGroupPopup(id,useSelection:true);
                        ImGui.PopID();
                    }
                }
                else foreach(var id in settings.Rules.Keys.ToArray())
                {
                    string name=Name(id);
                    if(!name.Contains(favoriteFilter,StringComparison.OrdinalIgnoreCase) && !id.ToString().Contains(favoriteFilter))continue;
                    ImGui.PushID((int)id);
                    var r=settings.Rules.GetValueOrDefault(id)??new();
                    var position=r.Pin>=0?$"固定 {r.Pin+1}":r.Front?"前列":"留在背包";
                    int slot=Array.FindIndex(bag,x=>x?.Id==id);
                    int total=bag.Where(x=>x?.Id==id).Sum(x=>x!.Count);
                    string amount=r.Amount==0?"保留现有":$"{r.Amount} 个  {Grades[(int)r.Quality]}  {(r.Refill?"自动补充":"不补充")}";
                    if(ImGui.Selectable($"{name}    ×{total}###favorite",selected.Contains(id)))
                    {
                        Select(id,slot,ImGui.GetIO().KeyCtrl);
                        if(slot>=0)page=slot/35;
                    }
                    ItemGroupPopup(id,useSelection:true);
                    ImGui.TextDisabled($"{position}    ·    {amount}");
                    Same();if(ImGui.SmallButton("取消常用")){settings.Rules.Remove(id);Change();}
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
        }
        EndPanel();
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left))dragging=0;
    }
}
