using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace CrossSort;

public sealed partial class Plugin
{
    private CompanyProfile? CurrentCompanyProfile=>config.CompanyProfiles.GetValueOrDefault(character);
    private string? manualCompanyRequest,manualCompanyId;
    private long nextManualCompany;

    private void ResetManualCompany()
    {
        manualCompanyRequest=manualCompanyId=null;
        nextManualCompany=0;
        blacklistSearch.Query=exchangeSearch.Query=legacyDeliverySearch.Query=legacyExchangeSearch.Query="";
    }

    private void StopManualCompany()
    {
        if(manualCompanyId!=null && manualCompanyId==companyTask?.Id)EndCompanyTask("已停止本次军团操作。");
        ResetManualCompany();
    }

    // 只轮询从这个页面提交的请求，不接管其他调用方的任务。关闭页面即停止。
    private void PollManualCompany(IFramework _)
    {
        if(manualCompanyRequest==null && manualCompanyId==null)return;
        if(!opened || section!=CompanyPage || !IpcReady){StopManualCompany();return;}
        var now=Environment.TickCount64;
        try
        {
            if(manualCompanyRequest is {} raw)
            {
                manualCompanyRequest=null;
                var result=BeginCompanyTask(raw,true,true);
                if(result!="running")
                {
                    companyNotice=result.StartsWith("failed:")?result[7..]:result;
                    return;
                }
                manualCompanyId=companyTask!.Id;
            }
            if(manualCompanyId is not {} id)return;
            if(companyTask?.Id!=id){manualCompanyId=null;return;}
            if(now<nextManualCompany)return;
            nextManualCompany=now+150;
            if(PollCompanyTask(id,false,true)!="running")manualCompanyId=null;
        }
        catch(Exception e)
        {
            StopManualCompany();
            log.Warning(e,"军团操作失败");
            companyNotice="无法核实角色、背包或军团状态，已停止。";
        }
    }

    private bool companyExchangeTab;

    private void DrawCompanyPage()
    {
        if(!IpcReady){ImGui.TextDisabled("登录角色并退出演示模式后即可设置。");return;}
        if(manualCompanyId!=null || manualCompanyRequest!=null)
        {
            if(companyNotice!="")ImGui.TextWrapped(companyNotice);
            if(Button("停止本次操作"))StopManualCompany();
            ImGui.TextWrapped("离开本页将停止后续动作。已提交的交易无法撤销。");
            return;
        }
        if(companyTask!=null || loopTask!=null)
        {
            if(companyNotice!="")ImGui.TextWrapped(companyNotice);
            ImGui.TextDisabled("正在执行外部任务，结束后可操作。");
            return;
        }

        if(ViewTab("交装",!companyExchangeTab))companyExchangeTab=false;
        Flow("军票兑换");
        if(ViewTab("军票兑换",companyExchangeTab))companyExchangeTab=true;
        string owner=$"{objects.LocalPlayer?.Name.TextValue}  ·  按角色自动保存";
        Flow(owner);
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(owner);
        ImGui.Separator();
        const string savedNotice="当前角色的军团设置已保存。";
        if(companyNotice!="" && companyNotice!=savedNotice)ImGui.TextWrapped(companyNotice);

        var profile=CurrentCompanyProfile??new();
        ImGui.PushID(companyExchangeTab?"exchange":"delivery");
        try
        {
            if(companyExchangeTab?DrawManualExchange(profile):DrawManualDelivery(profile))
            {
                config.CompanyProfiles[character]=profile;
                pi.SavePluginConfig(config);
                companyNotice=savedNotice;
            }
            DrawCompanyAction(profile,companyExchangeTab);
        }
        finally{ImGui.PopID();}
    }

    private void DrawCompanyAction(CompanyProfile profile,bool purchase)
    {
        bool valid=purchase
            ?profile.ValidExchange && SelectedProduct(CompanyProductCatalog(),profile.Product)!=null
            :profile.ValidDelivery;
        bool busy=NewTaskBlocked;
        bool inCity=CompanyDesk(player.GrandCompany.RowId).City is >0 and var city && client.TerritoryType==city;
        string action=purchase?"兑换一次":"交装一次";
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        if(purchase && profile.Product==0)ImGui.TextDisabled("请先选择兑换物品。");
        else if(!valid)ImGui.TextColored(Amber,"请先核对上方设置。");
        else if(busy)ImGui.TextDisabled("正在处理其他任务，请稍后重试。");
        else if(!inCity)ImGui.TextDisabled("请前往所属军团的军部。");
        else ImGui.TextDisabled(purchase?"请站在军需官附近。":"请站在人事负责人附近。");
        RightButtons(action);
        ImGui.BeginDisabled(!valid || busy || !inCity);
        try
        {
            if(Primary(action))manualCompanyRequest=profile.Request(character,player.GrandCompany.RowId,purchase);
        }
        finally{ImGui.EndDisabled();}
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Amber,"交易不可撤销。离开本页将停止后续动作。");
        ImGui.PopTextWrapPos();
    }

    // 宽窗口并排展示选择和设置，窄窗口交给工作区整体滚动。
    private bool CompanyEditor(Func<bool> picker,Func<bool> settings)
    {
        var room=ImGui.GetContentRegionAvail()/Scale;
        float footer=(ImGui.GetFrameHeightWithSpacing()+ImGui.GetTextLineHeightWithSpacing()+
                      2*ImGui.GetStyle().ItemSpacing.Y)/Scale;
        var layout=WorkspaceLayout.Company(room.X,room.Y-footer);
        if(layout.Stacked)
        {
            bool picked=picker();
            ImGui.Spacing();ImGui.Separator();ImGui.Spacing();
            return picked | settings();
        }
        bool edited=false;
        bool visible=ImGui.BeginChild("##items",new(layout.Width*Scale,layout.Height*Scale),true,
            ImGuiWindowFlags.AlwaysUseWindowPadding);
        try{if(visible)edited=picker();}
        finally{ImGui.EndChild();}
        Same();
        visible=ImGui.BeginChild("##rules",new(0,layout.Detail*Scale),true,ImGuiWindowFlags.AlwaysUseWindowPadding);
        try{if(visible)edited|=settings();}
        finally{ImGui.EndChild();}
        return edited;
    }

    private bool DrawManualExchange(CompanyProfile profile)
    {
        int product=(int)profile.Product,reserve=profile.Reserve,limit=profile.Limit,threshold=profile.Threshold;
        bool edited=CompanyEditor(()=>DrawCompanyProduct(ref product),()=>
        {
            bool changed=false;
            PreferenceRow("兑换门槛","军票达到此数量时才兑换。",()=>
                changed|=DutyNumber("军票",ref threshold,1,99999));
            PreferenceRow("保留军票","兑换后至少保留的军票数量。",()=>
                changed|=DutyNumber("军票",ref reserve,0,99999));
            PreferenceRow("单次兑换上限","每次可兑换 1 至 99 件。",()=>
                changed|=DutyNumber("件",ref limit,1,99));
            if(threshold<=reserve)ImGui.TextColored(Amber,"兑换门槛应高于保留量。");
            ImGui.TextWrapped("仅支持普通背包物品和探险币。实际件数由可用军票、商品单价和背包余量决定。");
            return changed;
        });
        if(!edited)return false;
        profile.Product=product is >0 and <1000000?(uint)product:0;
        profile.Reserve=reserve;
        profile.Limit=limit;
        profile.Threshold=threshold;
        return true;
    }

    private bool DrawManualDelivery(CompanyProfile profile)=>CompanyEditor(()=>DrawCompanyBlacklist(profile),()=>
    {
        int limit=profile.DeliveryLimit,min=profile.MinLevel,max=profile.MaxLevel,slots=profile.AtMostSlots;
        bool use=profile.UseSlots,changed=false;
        PreferenceRow("单次交装上限","每次可交纳 1 至 140 件。",()=>
            changed|=DutyNumber("件",ref limit,1,140));
        PreferenceRow("装备品级","只交纳范围内的稀有品，含上下限。",()=>
        {
            changed|=DutyNumber("至##min",ref min,1,9999);
            Flow(104*Scale);
            changed|=DutyNumber("##max",ref max,1,9999);
        });
        if(!LoopAccess.ValidRange(min,max))ImGui.TextColored(Amber,"最低品级不能高于最高品级。");
        PreferenceRow("背包空格限制","开启后，仅在主背包空格不超过设定值时交装。",()=>
        {
            changed|=ImGui.Checkbox(use?"已开启###enabled":"已关闭###enabled",ref use);
            if(!use)return;
            Flow(144*Scale);
            changed|=DutyNumber("格",ref slots,0,139);
        });
        if(changed)
        {
            profile.DeliveryLimit=limit;
            profile.MinLevel=min;
            profile.MaxLevel=max;
            profile.UseSlots=use;
            profile.AtMostSlots=slots;
        }
        ImGui.TextColored(Gold,"装备保护");
        ImGui.TextWrapped("仅交主背包内的装备。跳过黑名单、套装、重复件、优质、改造、已有精炼度、古武和整理规则保留品。");
        ImGui.TextWrapped("请将游戏筹备列表设为「隐去兵装库中的物品」。");
        return changed;
    });

    private bool DrawCompanyBlacklist(CompanyProfile profile)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold,"交装黑名单");
        if(profile.Blacklist is not {} list)
        {
            ImGui.TextColored(Amber,"黑名单损坏，已阻止交装。");
            if(!Button("重新建立空黑名单"))return false;
            profile.Blacklist=[];
            return true;
        }
        Flow("512 / 512 件");
        ImGui.TextDisabled($"{list.Count} / 512 件");
        bool changed=false;
        if(list.Count>=512)ImGui.TextDisabled("已达 512 项上限，请先移除不再需要的装备。");
        else
        {
            int fromBag=0;
            ImGui.SetNextItemWidth(Math.Min(220*Scale,ImGui.GetContentRegionAvail().X));
            PickDeliveryItem(list,ref fromBag,false);
            if(fromBag>0)changed|=list.Add((uint)fromBag);
            if(list.Count<512)
            {
                Flow(305*Scale);
                int selected=DrawCompanySearch(blacklistSearch,null,0,list);
                if(selected>0)changed|=list.Add((uint)selected);
            }
        }
        ImGui.Spacing();
        if(list.Count==0)
        {
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Amber,"黑名单为空。所有符合条件且未受保护的装备均可交纳。");
            ImGui.PopTextWrapPos();
        }
        else changed|=CompanyBlacklistRows(list);
        return changed;
    }
}
