using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace CrossSort;

public sealed partial class Plugin
{
    private static unsafe GearPiece BatchPiece(uint id,bool gear)
    {
        var p=SingleGear(id,gear);
        if(p==null || p->Flags!=InventoryItem.ItemFlags.None)
            throw new InvalidOperationException("缺少已确认的普通品质物品，未继续。");
        return new(id,(int)p->Container,p->Slot,false,p->CrafterContentId,p->Condition,p->SpiritbondOrCollectability);
    }

    private unsafe void CheckOffer(GearJob job)
    {
        var queue=job.Sequence!;
        var line=queue.Current;
        if(!ReferenceEquals(line.Order,job.Order) || !queue.CanIssue(Allowances(),Accepted(line.Task.Id)) ||
           job.Zone!=line.Issuer!.Territory || CurrentJob()!=line.Task.Crafter)
            throw new InvalidOperationException("额度、职业或已接理符已变化。");
        var manager=QuestManager.Instance();
        if(manager==null || manager->NumAcceptedLeveQuests>=manager->LeveQuests.Length)
            throw new InvalidOperationException("没有可用的理符任务栏位。");
        CheckGearStart(job.Order,true,false);
        var bag=Read(Bag,140);
        if(bag==null || !Ordered("bag") || SorterBusy("bag") ||
           bag.Count(x=>x==null)<(job.Order.Source.ByJob?1:job.Order.Source.Known-1))
            throw new InvalidOperationException("背包空位不足或未就绪，暂不接取。");
        var source=BatchPiece(job.Order.Item.Id,false);
        job.BatchSource??=source;
        if(job.BatchSource!=source)throw new InvalidOperationException("装备箱位置或状态已改变。");
    }

    private unsafe void StartIssue(GearJob job)
    {
        var line=job.Sequence!.Current;
        if(!ChangeGear(job,line.Task.Crafter))return;
        CheckOffer(job);
        var targets=TargetSystem.Instance();
        if(targets==null || !AtGearActor(job,out var actor) || actor==null ||
           actor.BaseId!=line.Issuer!.Actor || Visible("GuildLeve") || Visible("JournalDetail"))
            throw new InvalidOperationException("无法核实理符发行人。");
        var npc=(NativeObject*)actor.Address;
        if(targets->GetTargetObject()!=npc)targets->SetHardTarget(npc);
        if(targets->GetTargetObject()!=npc)throw new InvalidOperationException("未选中理符发行人。");
        job.Enter(GearStep.Issue,"接取理符 · "+line.Task.Name,30);
        targets->InteractWithObject(npc,true);
    }

    private static unsafe int NamedEntry(AtkUnitBase* menu,string label)=>
        RetainerTour.MenuIndex(ReadMenuLabels(menu),label);

    private static unsafe string[] ReadMenuLabels(AtkUnitBase* menu)
    {
        var popup=&((AddonSelectString*)menu)->PopupMenu.PopupMenu;
        if(popup->EntryNames==null || popup->EntryCount is <1 or >32)return [];
        var labels=new List<string>();
        for(int i=0;i<popup->EntryCount;i++)
        {
            var name=popup->EntryNames[i].Value;
            if(name==null)return [];
            labels.Add(MemoryHelper.ReadSeStringNullTerminated((nint)name).TextValue.Trim());
        }
        return labels.ToArray();
    }

    private static unsafe void OfferCallback(AtkUnitBase* addon,int command,int leve)
    {
        AtkValue* args=stackalloc AtkValue[3];
        args[0]=new(){Type=AtkValueType.Int,Int=command};
        args[1]=new(){Type=AtkValueType.Int,Int=command==13?1:leve};
        args[2]=new(){Type=AtkValueType.Int,Int=leve};
        addon->FireCallback(command==13?3u:2u,args,true);
    }

    private unsafe void PollIssue(GearJob job,long now)
    {
        var queue=job.Sequence!;
        var line=queue.Current;
        if(gui.GameUiHidden || UnsafeWindow() || Visible("Request") || Visible("JournalResult") ||
           CurrentJob()!=line.Task.Crafter || BellOpen())
            throw new InvalidOperationException("接取时出现其他交互，未继续。");
        var list=Ready("GuildLeve");
        var menu=Ready("SelectString");
        var talk=Ready("Talk");
        if(job.AcceptSent && queue.NeedsIssue)
        {
            int live=Allowances();
            if(live!=queue.Expected && live!=queue.Expected-line.Cost)
                throw new InvalidOperationException("实际扣除的额度与计划不符。");
            if(!queue.ConfirmIssue(live,Accepted(line.Task.Id)))return;
            job.Message="已接取并核对额度，退出理符列表";
            job.AfterAccept=now;
        }
        if(!queue.NeedsIssue && list==null && menu==null && talk==null)
        {
            if(Visible("JournalDetail") || Visible("GuildLeve") || BlockingReason()!="" || now-job.AfterAccept<800)return;
            if(!Accepted(line.Task.Id) || Allowances()!=queue.Expected)
                throw new InvalidOperationException("未能复核已接理符。");
            job.Actor=0;job.Zone=0;job.Enter(GearStep.Locate,"前往收货人 · "+line.Order.Destination!.Name,300);
            return;
        }
        var targets=TargetSystem.Instance();
        var issuer=objects.FirstOrDefault(x=>x.GameObjectId==job.Actor && x.BaseId==line.Issuer!.Actor);
        if(targets==null || issuer==null || issuer.Address==0 ||
           targets->GetTargetObject()!=(NativeObject*)issuer.Address)
            throw new InvalidOperationException("交互目标已改变。");
        if(list!=null)
        {
            if(!queue.NeedsIssue)
            {
                if(!job.ClosedLeves){job.ClosedLeves=true;SelectEntry(list,-1);}
                return;
            }
            var detail=(AddonJournalDetail*)Ready("JournalDetail");
            if(detail==null)return;
            if(!job.OfferChosen)
            {
                CheckOffer(job);
                job.OfferChosen=true;job.Next=now+600;
                OfferCallback(list,13,(int)line.Task.Id);
                return;
            }
            if(detail->DutyNameTextNode==null || detail->AcceptMapButton==null ||
               !detail->AcceptMapButton->IsEnabled)return;
            var text=detail->DutyNameTextNode->GetText().Value;
            if(text==null)return;
            string title=MemoryHelper.ReadSeStringNullTerminated((nint)text).TextValue.Trim();
            if(title!=line.Task.Name.Trim())
            {
                job.Message="等待匹配理符详情 · "+line.Task.Name;
                return;
            }
            CheckOffer(job);
            job.AcceptSent=true;job.Message="等待接取及额度核实 · "+line.Task.Name;
            OfferCallback(&detail->AtkUnitBase,3,(int)line.Task.Id);
            return;
        }
        if(menu!=null)
        {
            int index=NamedEntry(menu,"制作任务");
            if(index<0)throw new InvalidOperationException("未找到「制作任务」，请检查理符解锁状态。");
            if(!queue.NeedsIssue)
            {
                if(!job.LeftIssuer){job.LeftIssuer=true;SelectEntry(menu,-1);}
            }
            else if(!job.MenuChosen){job.MenuChosen=true;SelectEntry(menu,index);}
            return;
        }
        if(talk!=null && ++job.TalkCount<=6)AdvanceGreeting(talk);
    }
}
