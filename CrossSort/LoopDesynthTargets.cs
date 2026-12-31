using Dalamud.Plugin.Ipc;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using Category=FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentSalvage.SalvageItemCategory;

namespace CrossSort;

public sealed partial class Plugin
{
    private uint desynthCap;

    // 选择和确认前各查询一次当前职业的游戏推荐。跨帧等候计算，只读取结果，不换装。
    private unsafe bool CheckRecommended(InventoryManager* inv,LoopItemRun run,DesynthRecommendation snapshot,long now)
    {
        var ui=UIModule.Instance();
        var module=ui!=null?ui->GetRecommendEquipModule():null;
        if(module==null || RecommendEquipModule.MemberFunctionPointers.SetupForClassJob==null ||
           run.Job is 0 or >255 || module->RecommendedItems.Length<DesynthRecommendation.Slots)
            throw new InvalidOperationException("游戏推荐装备功能不可用，已停止分解。");
        if(module->IsUpdating)return false;
        var worn=LoopContainer(inv,InventoryType.EquippedItems);
        if(worn->Size<DesynthRecommendation.Slots)
            throw new InvalidOperationException("无法核对当前穿戴，已停止分解。");
        Span<uint> current=stackalloc uint[DesynthRecommendation.Slots];
        current.Clear();
        var stamp=Interlocked.Read(ref lastInventoryChange);
        for(int i=0;i<current.Length;i++)
        {
            if(i==5)continue;
            var slot=&worn->Items[i];
            if(slot->ItemId==0)continue;
            if(slot->IsSymbolic || slot->Container!=InventoryType.EquippedItems || slot->Slot!=i)
                throw new InvalidOperationException("穿戴装备位置不符，已停止分解。");
            current[i]=slot->GetItemId();
        }
        if(!snapshot.Pending && !snapshot.Ready)
        {
            if(!snapshot.Begin(current,stamp,run.Step==LoopItemStep.Confirm) || !module->SetupForClassJob((byte)run.Job))
                throw new InvalidOperationException("无法计算当前职业的推荐装备，已停止分解。");
            run.Next=now+200;
            return false;
        }
        if(module->Level==0 || module->Level!=player.Level || !snapshot.Matches(run.Job,module->ClassJob,current,stamp))
            throw new InvalidOperationException("职业、等级、穿戴或库存已变化，已停止分解。");
        Span<uint> result=stackalloc uint[DesynthRecommendation.Slots];
        result.Clear();
        var sheet=data.GetExcelSheet<Item>();
        for(int i=0;i<result.Length;i++)
        {
            if(i==5)continue;
            var slot=module->RecommendedItems[i].Value;
            if(slot==null || slot->ItemId==0)continue;
            if(slot->IsSymbolic || !EquipmentPages.Contains(slot->Container) ||
               sheet.GetRowOrDefault(slot->GetBaseItemId()) is not {} gear || gear.EquipSlotCategory.RowId==0 ||
               i==0 && gear.EquipSlotCategory.RowId is not (1 or 13))
                throw new InvalidOperationException("推荐装备来源或部位不符，已停止分解。");
            var page=LoopContainer(inv,slot->Container);
            if(slot->Slot<0 || slot->Slot>=page->Size || page->Items[slot->Slot].GetItemId()!=slot->GetItemId())
                throw new InvalidOperationException("推荐装备位置已变化，已停止分解。");
            result[i]=slot->GetItemId();
        }
        // 游戏推荐不查主背包。选择和确认分别扫描一次，切换分类或开始下一件时重新取数。
        var plan=snapshot.Pending?ScanGearUpgrades(inv):null;
        if(plan!=null && !current.SequenceEqual(plan.Equipped.AsSpan(0,current.Length)))
            throw new InvalidOperationException("扫描装备期间穿戴已变化，已停止分解。");
        if(!snapshot.Verify(run.Job,module->ClassJob,current,result,Interlocked.Read(ref lastInventoryChange),plan?.ProtectedIds))
            throw new InvalidOperationException("推荐结果已变化，或缺少主手和当前穿戴部位的推荐，已停止分解。");
        return true;
    }

    private ICallGateSubscriber<byte,List<(uint,InventoryType?,byte?,RaptureGearsetModule.GearsetItemIndex)>> GearsetterGate()=>
        pi.GetIpcSubscriber<byte,List<(uint,InventoryType?,byte?,RaptureGearsetModule.GearsetItemIndex)>>(
            "Gearsetter.GetRecommendationsForGearset");

    private bool GearsetterAvailable()=>GearsetterGate().HasFunction;

    // 请求保护时必须成功读取全部套装。推荐缺少来源时保护同编号道具，不根据物品名猜测。
    private unsafe HashSet<(InventoryType,int)> ReadUpgradeSlots(InventoryManager* inv,
        RaptureGearsetModule* sets,HashSet<uint> protectedIds)
    {
        var gate=GearsetterGate();
        if(!gate.HasFunction)throw new InvalidOperationException("Gearsetter 不可用，已停止分解。");
        HashSet<(InventoryType,int)> slots=[];
        for(int i=0;i<sets->Entries.Length;i++)
        {
            ref var entry=ref sets->Entries[i];
            if(!entry.Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists))continue;
            if(!sets->IsValidGearset(i) || entry.Id!=i)
                throw new InvalidOperationException("无法核对套装编号，已停止分解。");
            var rows=gate.InvokeFunc(entry.Id);
            if(rows==null)throw new InvalidOperationException("未读到 Gearsetter 的升级推荐，已停止分解。");
            foreach(var (item,source,index,part) in rows)
            {
                if(item==0 && source==null && index==null)continue;
                uint id=item%1000000;
                if(id==0 || item>=2000000 || source.HasValue!=index.HasValue || !Enum.IsDefined(part))
                    throw new InvalidOperationException("Gearsetter 推荐数据无效，已停止分解。");
                if(DesynthOptions.ProtectCopies(part,source))protectedIds.Add(id);
                if(source==null || index==null)continue;
                if(!EquipmentPages.Contains(source.Value))
                    throw new InvalidOperationException("Gearsetter 推荐的装备来源不可核实，已停止分解。");
                var bag=LoopContainer(inv,source.Value);
                if(index.Value>=bag->Size || bag->Items[index.Value].GetBaseItemId()!=id)
                    throw new InvalidOperationException("Gearsetter 推荐与当前装备位置不符，已停止分解。");
                slots.Add((source.Value,index.Value));
            }
        }
        return slots;
    }

    // 选择与单件确认各做一次完整检查。只信任本次请求允许的游戏分类和实物槽位的交集。
    private unsafe LoopItemSlot ReadDesynthTarget(InventoryManager* inv,AgentSalvage* agent,LoopItemRun run,
        LoopAccess access)
    {
        var options=run.Options!;
        var state=PlayerState.Instance();
        if(state==null)throw new InvalidOperationException("无法读取当前分解职业。");
        var items=data.GetExcelSheet<Item>();
        if(options.SkillUp && desynthCap==0)
        {
            uint cap=0;
            foreach(var item in items)
                if(item.Desynth>0)cap=Math.Max(cap,item.LevelItem.RowId);
            if(cap==0)throw new InvalidOperationException("无法读取分解熟练度上限。");
            desynthCap=cap;
        }

        var sets=RaptureGearsetModule.Instance();
        HashSet<uint>? registered=null;
        HashSet<(InventoryType,int)>? upgrades=null;
        if(options.ProtectGearsets)
        {
            registered=RegisteredGear();
            if(sets==null)throw new InvalidOperationException("无法读取当前角色的套装。");
            if(options.ProtectGearsetter)
            {
                try{upgrades=ReadUpgradeSlots(inv,sets,registered);}
                catch(Exception e)
                {
                    log.Warning(e,"Gearsetter 升级推荐不可用");
                    throw new InvalidOperationException("无法核实 Gearsetter 推荐，已停止分解。",e);
                }
            }
        }

        if(!LoopSafe || loopItems!=run || run.Job!=player.ClassJob.RowId || !agent->IsAgentActive() ||
           agent->SelectedCategory!=run.Category || agent->ItemCount>140 || agent->ItemCount>0 && agent->ItemList==null)
            throw new InvalidOperationException("分解列表或角色状态变化，已停止。");
        var worn=LoopContainer(inv,InventoryType.EquippedItems);
        bool confirm=run.Step==LoopItemStep.Confirm;
        if(confirm && (uint)run.Row>=agent->ItemCount)return default;
        int end=confirm?run.Row+1:(int)agent->ItemCount;
        for(int i=confirm?run.Row:0;i<end;i++)
        {
            ref var row=ref agent->ItemList[i];
            var page=row.InventoryType;
            var slot=(int)row.InventorySlot;
            uint id=row.ItemId;
            if(!options.AllowsSource(run.Category,page,slot) || row.Quantity!=1 || row.ClassJob is <8 or >15 ||
               id is <=19 or >=1000000 or 10146 || run.Target!=0 && id!=run.Target ||
               run.Recommended?.Protects(id)==true)continue;
            var bag=LoopContainer(inv,page);
            if(slot>=bag->Size)throw new InvalidOperationException("分解列表中的装备位置超出仓库范围。");
            var p=&bag->Items[slot];
            if(p->IsSymbolic || p->ItemId!=id || p->Container!=page || p->Slot!=slot)continue;
            var candidate=new LoopItemSlot(id,(int)page,slot,p->Quantity,p->Condition,p->SpiritbondOrCollectability,
                p->CrafterContentId,p->Flags!=0 || p->GetMateriaCount()!=0 || p->GetStain(0)!=0 ||
                p->GetStain(1)!=0 || p->GetGlamourId()!=0);
            bool linked=registered!=null && (ArmoryLayout.Registered(id,registered) || sets->IsItemRegisteredToGearset(p));
            if(!options.AllowsItem(run.Target,candidate,linked,upgrades?.Contains((page,slot))==true) ||
               items.GetRowOrDefault(id) is not {} item || !access.CanDesynth(item.LevelItem.RowId,item.Rarity) ||
               !options.AllowsSkill(state->GetDesynthesisLevel(row.ClassJob),item.LevelItem.RowId,desynthCap) ||
               !LoopItemAllowed(false,id,run.Category==Category.InventoryHousing))continue;
            if(page==InventoryType.EquippedItems && item.EquipSlotCategory.RowId is not (3 or 4 or 5 or >=7 and <=12))
                continue;
            bool otherWorn=false;
            for(int j=0;j<worn->Size;j++)
            {
                if(page==InventoryType.EquippedItems && j==slot)continue;
                if(worn->Items[j].ItemId!=0 && worn->Items[j].GetBaseItemId()==id){otherWorn=true;break;}
            }
            if(!otherWorn)return candidate;
        }
        return default;
    }
}
