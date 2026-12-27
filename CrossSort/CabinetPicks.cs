using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private Dictionary<string,ClassJob>? openerRows;

    private unsafe string OpenerBlock(GearUse use,bool switching=false)
    {
        if(use.OpeningJob is not {} job)return "职业不明确";
        var state=PlayerState.Instance();
        if(state==null || demo || player.ContentId!=character || character==0)return "角色未就绪";
        openerRows??=data.GetExcelSheet<ClassJob>().Where(j=>j.RowId!=0 && !j.Name.IsEmpty)
            .GroupBy(j=>j.Name.ToString()).ToDictionary(g=>g.Key,g=>g.First());
        if(!openerRows.TryGetValue(job,out var row))return "职业不明确";
        bool current=!switching && player.ClassJob.RowId==row.RowId;
        if(!GearUse.Unlocked(state->GetClassJobLevel((int)row.RowId,false),current,
            row.UnlockQuest.RowId==0 || QuestManager.IsQuestComplete(row.UnlockQuest.RowId)))return "未解锁";
        if(!current && FindGearset(row.RowId)<0)return "需保存带主手的套装";
        return "";
    }

    private string PickBlock(GearAdvice box,GearUse use)
    {
        if(KnownCabinet(use)==true)return "已收录";
        if(settings.GearProtected(box.Id) || sessionLocks.Contains(box.Id) ||
           settings.GearProtected(use.Id) || sessionLocks.Contains(use.Id))return "已保护";
        return OpenerBlock(use);
    }

    private bool DrawBoxTargets(GearAdvice box,List<Store> scope)
    {
        var selected=cabinetChoices.GetValueOrDefault(box.Id)??[];
        int available=CabinetCopies.Available(box,scope).Length;
        Hint($"已选 {selected.Count} / 可用 {available} 个箱子    每个职业限选一次");
        if(available==0 && selected.Count==0)return false;
        bool changed=false;
        for(int i=0;i<selected.Count+(selected.Count<available?1:0);i++)
        {
            bool add=i==selected.Count;
            ImGui.PushID(i);
            if(!add)
            {
                if(ImGui.SmallButton("移除##"+box.Id)){selected.RemoveAt(i);changed=true;}
                Same();
            }
            if(!changed && PickOpener(box,add?0:selected[i],selected) is {} pick)
            {
                if(add)selected.Add(pick.Id);else selected[i]=pick.Id;
                changed=true;
            }
            ImGui.PopID();
            if(changed)break;
        }
        if(changed)
        {
            cabinetChoices[box.Id]=selected;
            ClearBoxSources(box.Id);
        }
        return changed;
    }

    private void ClearBoxSources(uint id)
    {
        foreach(var key in cabinetSources.Keys.Where(k=>k.Box==id).ToArray())cabinetSources.Remove(key);
    }

    private GearUse? PickOpener(GearAdvice box,uint selected,List<uint>? taken=null)
    {
        ImGui.PushID((int)box.Id);
        var pick=box.Uses.FirstOrDefault(u=>u.Id==selected && u.Cabinet!=null);
        string problem=pick==null?"":PickBlock(box,pick);
        ImGui.SetNextItemWidth(Math.Min(405*Scale,ImGui.GetContentRegionAvail().X));
        GearUse? result=null;
        if(ImGui.BeginCombo("##opener",pick==null?(taken?.Count>0?"+ 再选一个职业…":"选择开箱职业与装备…"):$"{pick.OpeningJob}  →  {pick.Name}"))
        {
            foreach(var u in box.Uses.Where(x=>x.Cabinet!=null))
            {
                string why=taken!=null && u.Id!=selected && taken.Contains(u.Id)?"已选":PickBlock(box,u);
                string suffix=why!=""?why:CurrentJob()==u.OpeningJob?"当前职业":"自动切换";
                ImGui.BeginDisabled(why!="");
                if(ImGui.Selectable($"{u.OpeningJob??u.Job}  ·  {u.Name}    {suffix}##{u.Id}",u==pick))result=u;
                ImGui.EndDisabled();
            }
            ImGui.EndCombo();
        }
        if(problem!="")ImGui.TextColored(Amber,problem);
        ImGui.PopID();
        return result;
    }
}
