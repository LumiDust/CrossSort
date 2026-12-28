using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CrossSort;

public sealed partial class Plugin
{
    private Hook<AddonItemDetail.Delegates.GenerateItemTooltip>? stockDetail;
    private readonly HashSet<string> hintDiagnostics=[];
    private ulong detailRaw;
    private int detailRetries;
    private long detailNextCheck;
    private bool preferDescription;
    private byte[] renderedSection=[];

    private unsafe void RegisterStockDetail(IGameInteropProvider interop)
    {
        try
        {
            stockDetail=interop.HookFromAddress<AddonItemDetail.Delegates.GenerateItemTooltip>(
                (nint)AddonItemDetail.MemberFunctionPointers.GenerateItemTooltip,GenerateStockDetail);
            stockDetail.Enable();
            log.Information("CrossSort 库存提示已接入原生物品详情。");
        }
        catch(Exception ex)
        {
            stockDetail?.Dispose();stockDetail=null;
            log.Warning(ex,"CrossSort 库存提示初始化失败，已停用原生提示。");
        }
    }

    private unsafe void UnregisterStockDetail()
    {
        stockDetail?.Dispose();stockDetail=null;
        if(renderedSection.Length==0 || !client.IsLoggedIn)return;
        var agent=AgentItemDetail.Instance();
        if(agent!=null)agent->IsDirty=true;
    }

    private void HintDiagnostic(string message)
    {
        if(hintDiagnostics.Count<12 && hintDiagnostics.Add(message))
            log.Information("CrossSort 库存提示 · "+message);
    }

    private static unsafe ReadOnlySpan<byte> DetailText(StringArrayData* data,int index)=>
        index>=0 && index<data->Size && data->StringArray[index].HasValue ?
            data->StringArray[index].AsSpan():default;

    private static unsafe bool HasStockSection(AddonItemDetail* detail)=>
        ContainsSection(detail->ShopSellingPriceGroup,detail->ShopSellingPriceText) ||
        ContainsSection(detail->DescriptionGroup,detail->DescriptionText);

    private static unsafe bool ContainsSection(AtkResNode* group,AtkTextNode* node)=>
        group!=null && group->IsVisible() && node!=null && node->IsVisible() &&
        node->NodeText.AsSpan().IndexOf("[跨仓整理]"u8)>=0;

    private void TrackDetail(ulong raw)
    {
        if(detailRaw==raw)return;
        detailRaw=raw;detailRetries=0;preferDescription=false;renderedSection=[];detailNextCheck=0;
    }

    // The addon's input fields are still intact here. Once rendered, translated
    // text, newlines and formatting no longer match the original array bytes.
    private unsafe int PrepareDetail(NumberArrayData* numbers,StringArrayData* strings,out byte[] section)
    {
        section=[];
        if(!CanShowStock || strings==null || strings->StringArray==null || strings->Size is <=13 or >1024)return -1;
        ulong raw=gui.HoveredItem;
        uint id=StockHints.Item(raw);
        if(id<=19)return -1;
        TrackDetail(raw);
        var title=DetailText(strings,StockHints.Title);
        if(title.Length is 0 or >1024 || !StockHints.MatchesTitle(Name(id),SeString.Parse(title).TextValue))
        {
            HintDiagnostic("悬停物品与详情标题尚未同步");
            return -1;
        }
        section=StockSection(raw);
        if(section.Length==0)return -1;
        int flags=numbers!=null && numbers->Size>5 && numbers->IntArray!=null?numbers->IntArray[5]:0;
        int slot=StockHints.Target(flags,!DetailText(strings,StockHints.Vendor).IsEmpty,
            !DetailText(strings,StockHints.Description).IsEmpty,preferDescription);
        if(slot<0){HintDiagnostic("未提供售价或描述字段");return -1;}
        var appended=StockHints.Append(DetailText(strings,slot),section);
        if(appended==null)return -1;
        // Temporary managed copy for this generation only. Suppress recursive
        // updates and let the game lay out the full tooltip in one pass.
        strings->SetValue(slot,appended,false,true,true);
        return slot;
    }

    private unsafe void GenerateStockDetail(AddonItemDetail* detail,NumberArrayData* numbers,StringArrayData* strings)
    {
        int slot=-1;
        byte[] section=[];
        try
        {
            if(detail!=null)slot=PrepareDetail(numbers,strings,out section);
        }
        catch(Exception ex){HintDiagnostic("准备详情失败 · "+ex.GetType().Name);}
        try
        {
            stockDetail!.Original(detail,numbers,strings);
        }
        finally
        {
            if(slot>=0)
            {
                try
                {
                    // Only remove our exact section. Preserve additions made
                    // by other tooltip providers during the same call.
                    var restored=StockHints.Remove(DetailText(strings,slot),section);
                    if(restored!=null)strings->SetValue(slot,restored,false,true,true);
                    if(HasStockSection(detail))
                    {
                        renderedSection=section;
                        HintDiagnostic($"已核对原生详情中的跨仓整理 · 字段 {slot}");
                    }
                    else
                    {
                        preferDescription=slot==StockHints.Vendor;
                        HintDiagnostic($"字段 {slot} 未显示，等待详情刷新");
                    }
                }
                catch(Exception ex){HintDiagnostic("核对详情失败 · "+ex.GetType().Name);}
            }
        }
    }

    // HoveredItem can arrive one frame after the original tooltip. Ask for
    // a bounded native redraw in that case, or when the cached totals change.
    private unsafe void UpdateStockDetail()
    {
        if(stockDetail==null)return;
        long now=Environment.TickCount64;
        try
        {
            ulong raw=CanShowStock?gui.HoveredItem:0;
            if(StockHints.Item(raw)<=19)
            {
                if(renderedSection.Length>0 && raw==0 && client.IsLoggedIn && gui.HoveredItem==detailRaw)
                {
                    var agent=AgentItemDetail.Instance();
                    if(agent!=null)agent->IsDirty=true;
                }
                TrackDetail(0);
                return;
            }
            TrackDetail(raw);
            if(now<detailNextCheck)return;
            detailNextCheck=now+160;
            var addon=gui.GetAddonByName("ItemDetail");
            if(addon.IsNull || !addon.IsReady || !addon.IsVisible)return;
            var detail=(AddonItemDetail*)addon.Address;
            var current=StockSection(raw);
            bool shown=HasStockSection(detail);
            if(shown && current.AsSpan().SequenceEqual(renderedSection))
            {
                detailRetries=0;
                return;
            }
            if(!shown && current.Length==0)return;
            if(detailRetries>=2)
            {
                HintDiagnostic("本次悬停未核对到更新，停止重试");
                return;
            }
            var source=AgentItemDetail.Instance();
            if(source==null)return;
            detailRetries++;
            if(current.Length==0)renderedSection=[];
            source->IsDirty=true;
        }
        catch(Exception ex)
        {
            detailNextCheck=now+5000;
            HintDiagnostic("检查详情失败 · "+ex.GetType().Name);
        }
    }
}
