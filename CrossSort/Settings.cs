using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private string favoriteFilter="";
    private enum BagList { Favorites, NoBag, Once, Kits }
    private BagList bagList;
    private bool onlyHandy;
    private void OpenFavorites()
    {
        if(view!="bag"){page=0;focusSlot=-1;focus=0;selected.Clear();bagSelection.Clear();}
        section=2;view="bag";favoriteFilter="";bagList=BagList.Favorites;onlyHandy=false;kitCopy=null;kitPreview=null;
    }
    private void EditBagPreference(uint id)
    {
        Navigate(2);
        if(section!=2)return;
        int slot=Array.FindIndex(stores["bag"].Slots,x=>x?.Id==id);
        if(slot>=0)page=slot/35;
        Select(id,slot);
        if(settings.NoBag.Contains(id))bagList=BagList.NoBag;
    }
    private const string HandyTip="雇员有空位时仍可入库。满仓时优先留在背包或鸟包，不设数量、不主动补货。\n先按常用、已启用清单和备料保留，剩余物品再按满仓偏好分配。\n标记的装备也受自动开箱、交理符和收纳保护。";

    private static string BagSourceText(Rule? common,KitAmount? kit,bool handy)
    {
        List<string> labels=[];
        if(common!=null)
        {
            labels.Add(common.Amount==0?"常用 · 保留现有":$"常用 {common.Amount} · {Grades[(int)common.Quality]}"+(common.Refill?"":" · 不补充"));
            if(common.Pin>=0)labels.Add($"固定 {common.Pin+1}");
            else if(common.Front)labels.Add("前列");
        }
        if(kit!=null)labels.Add($"启用清单 {kit.Total}");
        if(handy)labels.Add("满仓留身边");
        return string.Join("    ",labels);
    }
    private void BagSourceHint(uint id)
    {
        string label=BagSourceText(settings.Rules.GetValueOrDefault(id),settings.KitGoals().GetValueOrDefault(id),settings.Handy.Contains(id));
        if(label!="")ImGui.TextDisabled(label);
    }
    private bool PreferenceControls()
    {
        if(!selected.Any(settings.NoBag.Contains))
        {
            bool handy=selected.All(settings.Handy.Contains);
            if(ImGui.Checkbox("满仓留身边",ref handy))
            {
                foreach(uint id in selected)settings.SetHandy(id,handy);
                Change();
            }
            if(ImGui.IsItemHovered())ImGui.SetTooltip(HandyTip+(!settings.KeepSpace?"\n勾选时会开启「优先腾空背包和鸟包」。":""));
            if(handy && selected.All(id=>settings.Rules.GetValueOrDefault(id) is {Amount:0}))
            {Flow("常用已保留现有量");ImGui.TextDisabled("常用已保留现有量");}
            else if(handy && !settings.KeepSpace){Flow("优先腾空已关闭");ImGui.TextDisabled("优先腾空已关闭");}
        }
        if(selected.Count!=1)return false;
        if(settings.Rules.ContainsKey(focus) && settings.FoodRule(focus,Info))
        {
            if(ImGui.SmallButton("常用食药"+(settings.UseFood?" · 已启用":" · 未启用")))
            {kitIndex=-1;ShowKits();return true;}
        }
        for(int i=0;i<settings.Kits.Count;i++)
        {
            var kit=settings.Kits[i];
            if(!kit.Items.TryGetValue(focus,out var q))continue;
            string state=!settings.Enabled(kit)?"未启用":settings.NoBag.Contains(focus)?"禁入已忽略":"已启用";
            if(ImGui.SmallButton($"{kit.Name} · {state} ×{q.Total}###source{i}"))
            {kitIndex=i;ShowKits();return true;}
        }
        return false;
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
                if(InKits || section!=2){EndPanel();return;}
                if(ImGui.SmallButton("取消选择")){focus=0;selected.Clear();bagSelection.Clear();focusSlot=-1;}
                ImGui.Separator();
            }
            if(ViewTab("留存偏好",bagList==BagList.Favorites))bagList=BagList.Favorites;
            Flow("不放入背包 999");if(ViewTab($"不放入背包 {settings.NoBag.Count}",bagList==BagList.NoBag))bagList=BagList.NoBag;
            Flow(DepositPick.SelectionLabel(deposits.Count));if(ViewTab(DepositPick.SelectionLabel(deposits.Count),bagList==BagList.Once))bagList=BagList.Once;
            ImGui.SetNextItemWidth(170*Scale);
            ImGui.InputTextWithHint("##favoriteSearch","物品名或 ID",ref favoriteFilter,64);
            if(favoriteFilter!=""){Same();if(ImGui.SmallButton("清除搜索"))favoriteFilter="";}
            if(bagList==BagList.Favorites)
            {
                if(settings.Handy.Count==0)onlyHandy=false;
                else
                {
                    Flow(180*Scale);
                    ImGui.Checkbox($"仅看满仓标记 {settings.Handy.Count}###onlyHandy",ref onlyHandy);
                    if(ImGui.IsItemHovered())ImGui.SetTooltip(HandyTip);
                }
                if(settings.Rules.Count==0 && settings.Handy.Count==0 && !settings.Kits.Any(settings.Enabled))
                    ImGui.TextWrapped("选择物品设置常用数量、品质、固定位置或满仓留身边。");
            }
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
                else foreach(var (id,common,kit,handy) in settings.BagPreferences(onlyHandy).ToArray())
                {
                    string name=Name(id);
                    if(!name.Contains(favoriteFilter,StringComparison.OrdinalIgnoreCase) && !id.ToString().Contains(favoriteFilter))continue;
                    ImGui.PushID((int)id);
                    int slot=Array.FindIndex(bag,x=>x?.Id==id);
                    int total=bag.Where(x=>x?.Id==id).Sum(x=>x!.Count);
                    StockIcon(id,"preference",true);
                    if(ImGui.Selectable($"{name}    背包 ×{total}###favorite",selected.Contains(id)))
                    {
                        Select(id,slot,ImGui.GetIO().KeyCtrl);
                        if(slot>=0)page=slot/35;
                    }
                    ItemGroupPopup(id,useSelection:true);
                    ImGui.TextDisabled(BagSourceText(common,kit,handy));
                    if(common!=null)
                    {
                        Flow("取消常用");
                        if(ImGui.SmallButton("取消常用")){settings.Rules.Remove(id);Change();}
                        if(ImGui.IsItemHovered())ImGui.SetTooltip("取消常用和固定位置。独立物资清单、满仓标记保留。");
                    }
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
        }
        EndPanel();
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left))dragging=0;
    }
}
