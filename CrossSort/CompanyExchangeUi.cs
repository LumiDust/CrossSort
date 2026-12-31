using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CrossSort;

public sealed partial class Plugin
{
    private static unsafe void CompanyClick(AtkUnitBase* addon,AtkComponentNode* node)
    {
        var e=node!=null?node->AtkEventManager.Event:null;
        for(int i=0;e!=null && i<16;i++,e=e->NextEvent)
        {
            if(e->Listener!=&addon->AtkEventListener || e->State.EventType!=AtkEventType.ButtonClick)continue;
            addon->ReceiveEvent(e->State.EventType,(int)e->Param,e);
            return;
        }
        throw new InvalidOperationException("未找到商店按钮对应的点击事件。");
    }

    private static unsafe bool CompanyTab(AtkUnitBase* shop,uint id)
    {
        var node=shop->GetNodeById(id);
        var button=node==null?null:node->GetAsAtkComponentRadioButton();
        if(button==null || button->OwnerNode==null || button->OwnerNode->NodeId!=id)
            throw new InvalidOperationException("军衔或货品分页布局不匹配。");
        if(button->IsSelected)return true;
        if(!button->IsEnabled)throw new InvalidOperationException("军票兑换分页不可用。");
        CompanyClick(shop,button->OwnerNode);
        return false;
    }

    private static unsafe int CompanyRow(AtkUnitBase* shop,CompanyOffer offer,out bool stackable)
    {
        // GrandCompanyExchange 使用每列 50 行的值表。回调只接受当前界面中唯一且与国服表相符的一行。
        var values=shop->AtkValuesSpan;
        if(shop->AtkValues==null || values.Length<3 || values[1].Type!=AtkValueType.UInt ||
           values[1].UInt is <1 or >50 || values[2].Type!=AtkValueType.UInt || values[2].UInt!=offer.Tier ||
           values.Length<467+values[1].UInt)throw new InvalidOperationException("军票商店值表或军衔分页不匹配。");
        int found=-1;
        stackable=false;
        for(int i=0;i<values[1].UInt;i++)
        {
            int n=17+i;
            if(values[n+300].Type!=AtkValueType.UInt)throw new InvalidOperationException("无法读取军票商品编号。");
            if(values[n+300].UInt!=offer.Id)continue;
            if(found!=-1 || values[n+50].Type!=AtkValueType.UInt || values[n+50].UInt!=offer.Price ||
               values[n+150].Type!=AtkValueType.UInt || values[n+150].UInt!=offer.Icon ||
               values[n+250].Type!=AtkValueType.Bool ||
               values[n+400].Type!=AtkValueType.UInt || !CompanyExchangeRules.MatchesRank(values[n+400].UInt,offer.Rank) ||
               values[n+450].Type!=AtkValueType.Bool || values[n+450].Bool!=(offer.Id==CompanyExchangeRules.Venture))
                throw new InvalidOperationException("商品、军衔、价格或兑换方式与国服数据不符。");
            found=i;
            stackable=values[n+250].Bool;
        }
        if(found<0)throw new InvalidOperationException("当前军票商店没有指定物品。");
        return found;
    }

    private static unsafe void RequestCompanyPurchase(AtkUnitBase* shop,CompanyPurchase run)
    {
        bool currency=run.Offer.Id==CompanyExchangeRules.Venture;
        AtkValue* args=stackalloc AtkValue[9];
        for(int i=0;i<9;i++)args[i]=default;
        args[0].SetInt(0);
        args[1].SetInt(run.Row);
        if(currency)args[2].SetInt(1);
        else args[2].SetUInt((uint)run.Batch);
        args[4].SetBool(true); // 军衔已通过角色状态、兑换表与当前行三方校验。
        args[5].SetBool(currency);
        if(currency)
        {
            args[6].SetUInt(run.Offer.Id);
            args[7].SetUInt(run.Offer.Icon);
            args[8].SetUInt((uint)run.Offer.Price);
        }
        shop->FireCallback(9,args,true);
    }

    private static unsafe void CompanyAmount(AtkUnitBase* dialog,CompanyPurchase run)
    {
        // 国服 ShopExchangeCurrencyDialog.uld 的 13 是数量，17 是交换（Addon 11427），18 是取消。
        var node=dialog->GetNodeById(13);
        var input=node==null?null:node->GetAsAtkComponentNumericInput();
        var submit=dialog->GetComponentButtonById(17);
        if(input==null || submit==null || submit->OwnerNode==null || submit->OwnerNode->NodeId!=17 ||
           input->Data.Min>run.Batch || input->Data.Max<run.Batch)
            throw new InvalidOperationException("探险币数量窗口或可兑换上限不匹配。");
        if(run.Step==CompanyStep.SetAmount)
        {
            run.Dialog=(nint)dialog;run.DialogId=dialog->Id;
            input->SetValue(run.Batch);
            return;
        }
        if(run.Dialog!=(nint)dialog || run.DialogId!=dialog->Id || input->Value!=run.Batch || !submit->IsEnabled)
            throw new InvalidOperationException("探险币兑换数量未生效或窗口已变化。");
        CompanyClick(dialog,submit->OwnerNode);
    }

    private unsafe string AdvanceCompanyExchange(CompanyPurchase run,long now)
    {
        const string window="GrandCompanyExchange",currency="ShopExchangeCurrencyDialog",yesno="SelectYesno";
        var shop=Ready(window);
        if(run.Step==CompanyStep.Close && !Visible(window))return BlockingReason()=="" && ActionIdle()?"succeeded":"running";
        if(Visible("SelectString") || Visible("Talk") || Visible("Request") || Visible("InputNumeric") ||
           (Visible(yesno) && run.Step is not (CompanyStep.Confirm or CompanyStep.Verify)) ||
           (Visible(currency) && run.Step is not (CompanyStep.SetAmount or CompanyStep.SubmitAmount or CompanyStep.Confirm)))
            return "failed:出现非预期窗口，已停止军票兑换。";
        if(run.Step==CompanyStep.Open)
        {
            if(shop==null)return "running";
            run.Shop=(nint)shop;run.ShopId=shop->Id;
            run.Enter(CompanyStep.Choose,now);
            return "running";
        }
        if(shop==null || run.Shop!=(nint)shop || run.ShopId!=shop->Id)return "failed:军票商店已关闭或切换。";
        if(run.Step==CompanyStep.Close)return "running";
        var offer=run.Offer;
        var balance=ReadCompanyBalance(run.Company,offer,out int room);
        if(run.Step==CompanyStep.Verify)
        {
            var status=CompanyExchangeRules.Settlement(run.Before,run.Expected,balance);
            if(status==CompanySettlement.Invalid)return "failed:军票扣款或到账数量异常，请人工核实。";
            if(status==CompanySettlement.Pending || Visible(yesno))return "running";
            run.Bought+=run.Batch;
            run.Before=balance;
            log.Information($"CrossSort 军票兑换已核实 · 物品 {offer.Id} × {run.Batch} · 消耗 {run.Batch*offer.Price} · 剩余 {balance.Seals}");
            if(run.Bought==run.Quantity)
            {
                run.Enter(CompanyStep.Close,now);
                SelectEntry(shop,-1);
            }
            else run.Enter(CompanyStep.Choose,now);
            return "running";
        }

        if(balance!=run.Before)return "failed:确认前军票或库存发生变化，已停止。";
        if(run.Step==CompanyStep.Choose)
        {
            // 国服切页后 RadioButton.IsSelected 可能仍为 false。按实际军衔页和商品列判断，
            // 未出现目标时才请求切页，真正提交前仍须通过 CompanyRow 全部字段校验。
            var values=shop->AtkValuesSpan;
            if(shop->AtkValues==null || values.Length<3 || values[2].Type!=AtkValueType.UInt ||
               values[1].Type!=AtkValueType.UInt || values[1].UInt>50 || values.Length<317+values[1].UInt)
                return "failed:军票商店分页数据不完整。";
            if(values[2].UInt!=offer.Tier)
            {
                CompanyTab(shop,(uint)(37+offer.Tier));
                run.Next=now+500;
                return "running";
            }
            bool present=false;
            for(int i=0;i<values[1].UInt;i++)
                if(values[317+i].Type==AtkValueType.UInt && values[317+i].UInt==offer.Id)present=true;
            if(!present)
            {
                CompanyTab(shop,(uint)(44+offer.Tab));
                run.Next=now+500;
                return "running";
            }
            run.Row=CompanyRow(shop,offer,out bool stackable);
            int remaining=run.Quantity-run.Bought;
            int batchLimit=stackable || offer.Id==CompanyExchangeRules.Venture?20:1;
            run.Batch=Math.Min(remaining,batchLimit);
            if(CompanyExchangeRules.Quantity(balance,run.Keep,remaining,offer.Price,room)<run.Batch)
                return "failed:剩余军票或容量不足，已停止。";
            run.Expected=new(balance.Seals-run.Batch*offer.Price,balance.Items+run.Batch);
            run.Enter(offer.Id==CompanyExchangeRules.Venture?CompanyStep.SetAmount:CompanyStep.Confirm,now);
            RequestCompanyPurchase(shop,run);
            return "running";
        }
        if(room<run.Batch || run.Expected.Seals<run.Keep || CompanyRow(shop,offer,out _)!=run.Row)
            return "failed:兑换行、容量或余额校验失败。";
        if(run.Step is CompanyStep.SetAmount or CompanyStep.SubmitAmount)
        {
            var dialog=Ready(currency);
            if(dialog==null)return "running";
            CompanyAmount(dialog,run);
            run.Enter(run.Step==CompanyStep.SetAmount?CompanyStep.SubmitAmount:CompanyStep.Confirm,now);
            return "running";
        }
        var confirm=(AddonSelectYesno*)Ready(yesno);
        if(confirm==null)return "running";
        if(confirm->PromptText==null || confirm->PromptText->GetText().Value==null ||
           confirm->YesButton==null || !confirm->YesButton->IsEnabled)return "running";
        var prompt=MemoryHelper.ReadSeStringNullTerminated((nint)confirm->PromptText->GetText().Value).TextValue;
        if(!CompanyExchangeRules.Matches(prompt,offer.Name,run.Batch,offer.Price*run.Batch))
            return "failed:确认框的物品、数量或军票总价不符，未确认购买。";
        run.Enter(CompanyStep.Verify,now);
        CompanyClick(&confirm->AtkUnitBase,confirm->YesButton->OwnerNode);
        return "running";
    }
}
