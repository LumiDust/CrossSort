using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool DrawLoopAccess(LoopAccess access)
    {
        ImGui.Separator();
        bool materia=access.AllowMateria;
        bool changed=ImGui.Checkbox("允许精炼身上精炼度已满的装备",ref materia);
        if(changed)access.AllowMateria=materia;

        ImGui.Separator();
        ImGui.TextUnformatted("雇员补货");
        ImGui.SetNextItemWidth(290*Scale);
        var kit=access.Kit??"";
        bool edited=PickLoopRestockKit(ref kit);
        bool valid=LoopSupplyKit(kit) is {Items.Count:>0};
        bool restock=access.AllowRestock && valid && !edited;
        ImGui.SameLine();
        ImGui.BeginDisabled(!valid || edited);
        bool toggled=ImGui.Checkbox("允许补货",ref restock);
        ImGui.EndDisabled();
        if(edited || toggled || restock!=access.AllowRestock)
        {
            access.Kit=kit;
            access.AllowRestock=restock;
            changed=true;
        }
        ImGui.TextWrapped("请先站在雇员铃旁。只从参与的雇员处补足所选清单的数量和品质，不制作或购买。换清单后需重新勾选。");
        if(settings.Kits.Count==0)ImGui.TextDisabled("请先在背包的物资清单中添加物品。");

        ImGui.Separator();
        ImGui.TextWrapped("开箱和分解各限一个物品 ID，只处理主背包中通过保护检查的物品。更换 ID 或修改每次上限后需重新勾选。");
        changed|=DrawLoopItemAccess(access,true);
        changed|=DrawLoopItemAccess(access,false);
        return changed;
    }

    private bool DrawLoopItemAccess(LoopAccess access,bool open)
    {
        ImGui.PushID(open?"loopCoffer":"loopDesynth");
        try
        {
            var label=open?"装备箱":"可分解装备";
            int id=(int)(open?access.CofferId:access.DesynthId);
            int limit=open?access.CofferLimit:access.DesynthLimit;
            bool enabled=open?access.AllowCoffer:access.AllowDesynth;
            ImGui.Separator();
            ImGui.SetNextItemWidth(280*Scale);
            bool edited=PickLoopBagItem(open,label,ref id);
            ImGui.SetNextItemWidth(105*Scale);
            edited|=ImGui.InputInt("物品 ID",ref id,0);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(70*Scale);
            edited|=ImGui.InputInt("每次上限（1–99）",ref limit,0);
            if(id is <0 or >=1000000){id=0;edited=true;}
            if(limit is <1 or >99){limit=Math.Clamp(limit,1,99);edited=true;}

            bool allowed=id>0 && LoopItemAllowed(open,(uint)id);
            bool next=enabled && allowed && !edited;
            ImGui.BeginDisabled(!allowed || edited);
            bool toggled=ImGui.Checkbox(open?"允许开箱":"允许分解",ref next);
            ImGui.EndDisabled();
            ImGui.SameLine();
            if(id==0)ImGui.TextDisabled($"选择{label}或输入 ID");
            else if(allowed)ImGui.TextUnformatted($"{Name((uint)id)} · 可授权");
            else ImGui.TextWrapped($"{Name((uint)id)} · 类型不符、受保护或无法识别");

            if(!edited && !toggled && next==enabled)return false;
            if(open)
            {
                access.CofferId=(uint)id;
                access.CofferLimit=limit;
                access.AllowCoffer=next;
            }
            else
            {
                access.DesynthId=(uint)id;
                access.DesynthLimit=limit;
                access.AllowDesynth=next;
            }
            return true;
        }
        finally{ImGui.PopID();}
    }

    private bool PickLoopBagItem(bool open,string label,ref int id)
    {
        if(!ImGui.BeginCombo("##loopCandidates",$"从主背包选择{label}…"))return false;
        try
        {
            HashSet<uint> seen=[];
            bool any=false;
            foreach(var page in Bag)
            foreach(ref readonly var slot in inventory.GetInventoryItems(page))
            {
                if(slot.IsEmpty || slot.IsHq || slot.IsCollectable || slot.IsRelic || slot.Quantity!=1)continue;
                var item=slot.BaseItemId;
                if(!seen.Add(item) || !LoopItemAllowed(open,item))continue;
                any=true;
                if(ImGui.Selectable($"{Name(item)} · ID {item}",id==item))
                {
                    id=(int)item;
                    return true;
                }
            }
            if(!any)ImGui.TextDisabled($"主背包中没有可选的{label}");
        }
        finally{ImGui.EndCombo();}
        return false;
    }
}
