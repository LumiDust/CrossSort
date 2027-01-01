using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using Item=Lumina.Excel.Sheets.Item;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly Stack<Action> stockProviders=new();
    private RestockReview? ipcRequest;
    private bool IpcReady=>!demo && character!=0 && client.IsLoggedIn && character==player.ContentId &&
        !condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut);
    private bool IpcBusy=>!framework.IsInFrameworkUpdateThread || !IpcReady || NewTaskBlocked;

    // UI drawing may be suspended while the framework and IPC callers still run.
    // Keep terminal states available to the caller until a new request is accepted.
    private void PollStockReview(IFramework _)
    {
        if(loopTask!=null && (!LoopSafe || Environment.TickCount64>=loopDeadline))
            EndLoopTask("副本维护已中断或轮询超时，已停止。");
        if(companyTask!=null && (!CompanySafe || Environment.TickCount64>=companyDeadline))
            EndCompanyTask("副本维护已中断或轮询超时，已停止。");
        if(ipcRequest is {Active:true} request)
            request.Poll(character,client.TerritoryType,Environment.TickCount64,!IpcReady || IpcConflict,Running);
    }

    // 只读查询。读档、过图或无可靠目录时不能把 0/0 当作已集齐。
    private string QueryDutyCollection(string request)
    {
        if(!framework.IsInFrameworkUpdateThread)return DutyCollectionIpc.Unknown;
        var owner=character;
        if(!IpcReady || !DutyCollectionIpc.TryParse(request,owner,out var conditionId))
            return DutyCollectionIpc.Unknown;
        try
        {
            if(TryDutyCollection(conditionId,out int collected,out int total) && IpcReady && owner==character)
                return DutyCollectionIpc.Progress(collected,total);
        }
        catch(Exception ex){log.Warning(ex,"无法核实副本装备收藏进度");}
        return DutyCollectionIpc.Unknown;
    }

    private void RegisterStockIpc()
    {
        void Getter<T>(string channel,Func<T> get)
        {
            var provider=pi.GetIpcProvider<T>("CrossSort."+channel);
            provider.RegisterFunc(get);
            stockProviders.Push(provider.UnregisterFunc);
        }
        void Call<T,R>(string channel,Func<T,R> call)
        {
            var provider=pi.GetIpcProvider<T,R>("CrossSort."+channel);
            provider.RegisterFunc(call);
            stockProviders.Push(provider.UnregisterFunc);
        }
        try
        {
            Getter("IsBusy",()=>IpcBusy);
            void RegisterLoop(string prefix,LoopChannel channel)
            {
                Call<string,string>(prefix+".Begin",raw=>BeginLoopTask(raw,channel));
                Call<string,string>(prefix+".Poll",id=>PollLoopTask(id,false,channel));
                Call<string,string>(prefix+".Cancel",id=>PollLoopTask(id,true,channel));
            }
            RegisterLoop("Duty.V2",LoopChannel.Duty);
            RegisterLoop("Inventory.V1",LoopChannel.Inventory);
            RegisterLoop("Inventory.V2",LoopChannel.Desynth);
            Call<string,string>("Gear.V1.Recommend",RecommendGear);
            Call<string,string>("Collection.V1.Duty",QueryDutyCollection);
            Call<string,string>("Collection.V2.Duty",QueryDutyCollectionV2);
            Call<string,string>("Storage.V1.Preview",raw=>RequestSpace(raw,true));
            Call<string,string>("Storage.V1.Begin",raw=>RequestSpace(raw,false));
            Call<string,string>("Storage.V1.Poll",id=>PollSpace(id,false));
            Call<string,string>("Storage.V1.Cancel",id=>PollSpace(id,true));
            Call<string,string>("Duty.V1.Check",raw=>BeginCompanyTask(raw,false));
            Call<string,string>("Duty.V1.Begin",raw=>BeginCompanyTask(raw,true));
            Call<string,string>("Duty.V1.Poll",id=>PollCompanyTask(id,false));
            Call<string,string>("Duty.V1.Cancel",id=>PollCompanyTask(id,true));
            Call<string,string>("Duty.V1.OpenSettings",OpenDutySettings);
            Call<string,string>("Duty.V1.ExchangeDefaults",input=>ReadExchangeDefaults(input,false));
            Call<string,string>("Company.V1.Check",raw=>BeginCompanyTask(raw,false,true));
            Call<string,string>("Company.V1.Begin",raw=>BeginCompanyTask(raw,true,true));
            Call<string,string>("Company.V1.Poll",id=>PollCompanyTask(id,false,true));
            Call<string,string>("Company.V1.Cancel",id=>PollCompanyTask(id,true,true));
            Call<string,string>("Company.V1.BagGear",CompanyBagGear);
            Call<string,string>("Company.V1.Offers",input=>
                input=="" && framework.IsInFrameworkUpdateThread && CurrentCompanyOffers().Count>0?companyOffersPayload:"");
            Call<string,string>("Company.V1.ExchangeDefaults",input=>ReadExchangeDefaults(input,true));
            Call<uint,string>("GetStock",id=>StockQuery(null,false,id));
            Call<string,string>("PlanRestock",json=>StockQuery(json,false));
            Call<string,string>("RequestRestock",json=>StockQuery(json,true));
            Call<string,string>("V1.GetStockBatch",json=>StockQuery(json,false,query:StockIpc.Query.Batch));
            Call<string,string>("V1.PlanRestockByQuality",json=>StockQuery(json,false,query:StockIpc.Query.Quality));
            Call<string,string>("V1.RequestRestockByQuality",json=>StockQuery(json,true,query:StockIpc.Query.Quality));
            Call<string,string>("GetRequestStatus",id=>
                !framework.IsInFrameworkUpdateThread || !IpcReady || ipcRequest is not {} request || request.Id!=id
                    ?"unknown":request.State);
            Call<uint,bool>("OpenItem",id=>OpenStockPage(id));
            Getter("OpenPreview",()=>OpenStockPage(null));
            framework.Update+=PollStockReview;
            stockProviders.Push(()=>framework.Update-=PollStockReview);
            // Publish the version last and remove it first on unload.
            Getter("ApiVersion",()=>StockIpc.Version);
            log.Information($"CrossSort IPC v{StockIpc.Version} 已就绪。");
        }
        catch(Exception e)
        {
            UnregisterStockIpc();
            log.Warning(e,"CrossSort IPC 注册失败，已停用外部调用。");
        }
    }
    private void UnregisterStockIpc()
    {
        if(spaceRequest is {Active:true})EndTour("插件卸载，已停止腾空。");
        spaceRequest=null;
        ipcRequest=null;
        while(stockProviders.TryPop(out var unregister))
        {
            try{unregister();}
            catch(Exception e){log.Warning(e,"CrossSort IPC 注销失败。");}
        }
    }
    private bool StockItemExists(uint id)=>id is >19 and <1000000 &&
        data.GetExcelSheet<Item>().GetRowOrDefault(id) is {} item && !item.Name.IsEmpty && item.Icon!=0;

    private string OpenDutySettings(string key)
    {
        try
        {
            return DutySettingsIpc.OpenSettings(key,!IpcBusy && !gui.GameUiHidden,tab=>
            {
                requestedDutyTab=tab;
                companyWindow=true;
            });
        }
        catch(Exception e){log.Warning(e,"无法打开副本维护设置。");return "unavailable";}
    }

    // 仅供选择黑名单，不以当前是否可交纳过滤。装备保护仍在选择行和确认报酬时复核。
    private string CompanyBagGear(string input)
    {
        try
        {
            if(input!="" || !framework.IsInFrameworkUpdateThread || !IpcReady)return "";
            var sheet=data.GetExcelSheet<Item>();
            SortedSet<uint> ids=[];
            foreach(var page in Bag)
            foreach(ref readonly var slot in inventory.GetInventoryItems(page))
            {
                if(slot.IsEmpty || slot.IsHq || slot.IsCollectable)continue;
                uint id=slot.BaseItemId;
                if(id is 0 or >999999 || sheet.GetRowOrDefault(id) is not {} item ||
                   item.Name.IsEmpty || item.EquipSlotCategory.RowId==0 || RelicWeapons.Identify(item,item.Name.ToString())!=0)continue;
                ids.Add(id);
            }
            return string.Join(',',ids);
        }
        catch(Exception e){log.Warning(e,"无法读取主背包装备。");return "";}
    }

    private string ReadExchangeDefaults(string input,bool general)
    {
        try
        {
            if(!framework.IsInFrameworkUpdateThread || !IpcReady)return "";
            bool Available(uint id)
            {
                if(player.GrandCompany.ValueNullable is not {} company || company.RowId is <1 or >3)return false;
                var rank=player.GetGrandCompanyRank(company);
                return rank>0 && FindCompanyOffer(id,(byte)company.RowId,rank).Id==id;
            }
            return general ? DutySettingsIpc.CompanyDefaults(input,CurrentCompanyProfile,Available)
                           : DutySettingsIpc.ExchangeDefaults(input,CompanyAccess,Available);
        }
        catch(InvalidOperationException){return "";}
        catch(Exception e){log.Warning(e,"无法核实军票商品设置。");return "";}
    }

    private bool OpenStockPage(uint? item)
    {
        try
        {
            if(IpcBusy || gui.GameUiHidden || item.HasValue && !StockItemExists(item.Value))return false;
            Open();
            if(item is {} id){Navigate(6);LookUp(id);}
            else Navigate(0);
            return true;
        }
        catch(Exception e){log.Warning(e,"CrossSort IPC 打开界面失败。");return false;}
    }
    private string StockQuery(string? json,bool submit,uint? item=null,StockIpc.Query query=StockIpc.Query.Totals)
    {
        try
        {
            if(!framework.IsInFrameworkUpdateThread)return StockIpc.Error("wrongThread");
            if(!IpcReady)return StockIpc.Error("notReady");
            // Read-only queries cannot navigate away from a pending review.
            if(submit?NewTaskBlocked:StockQueryConflict || ipcRequest?.Active==true)return StockIpc.Error("busy");
            StockIpc.Goal[]? goals=item is {} id
                ?StockItemExists(id)?[new(id,0)]:null
                :StockIpc.Parse(json,StockItemExists,query);
            if(goals==null || submit && (query==StockIpc.Query.Batch || item!=null))return StockIpc.Error("invalidRequest");
            if(submit)
            {
                if(goals.Any(x=>StockIpc.Blocked(settings,x.ItemId)))return StockIpc.Error("blocked");
                if(PickupBlock()!="" || UnsafeWindow())return StockIpc.Error("busy");
            }
            var slots=ReadContents(Bag,140,stackalloc int[Bag.Length],out _,out _);
            if(slots==null)return StockIpc.Error("notReady");
            var scope=LookupStores().Where(s=>s.Key!="bag" && Included(s.Key))
                .Prepend(new("bag","背包",slots,DateTime.Now)).ToArray();
            bool incomplete=requiresRead || MissingStock(freshBag:true).Any();
            var report=StockIpc.Inspect(goals,settings,scope,incomplete);
            if(!submit)return report.Reply();
            var request=new RestockReview(report,character,client.TerritoryType,Environment.TickCount64);
            string reply=report.Reply(request.Id);
            ipcRequest=request;
            return reply;
        }
        catch(Exception e)
        {
            log.Warning(e,"CrossSort IPC 库存查询失败。");
            return StockIpc.Error("unavailable");
        }
    }

    private void DrawStockReview(RestockReview request)
    {
        if(request.Quick is {} quick){DrawQuickPickup(request,quick);return;}
        bool show=true;
        var report=request.Report;
        var screen=ImGui.GetIO().DisplaySize;
        ImGui.SetNextWindowSize(Vector2.Min(screen-new Vector2(12),
            new Vector2(585,160+Math.Min(12,report.Items.Length)*28)*Scale),ImGuiCond.Always);
        if(ImGui.Begin((request.Local?"跨仓整理 · 补货核对":"跨仓整理 · 外部补货请求")+"###CrossSortRestock",ref show,
            ImGuiWindowFlags.NoCollapse|ImGuiWindowFlags.NoResize))
        {
            try
            {
                ImGui.TextColored(Gold,$"共 {report.Items.Length} 种材料  ·  目标为背包最终数量");
                ImGui.TextWrapped("确认后按当前范围核对雇员和鸟包，取出可用部分。实际取量可能随库存变化。");
                if(report.Incomplete)ImGui.TextColored(Amber,"部分仓库未读取，缺口仅供参考。");
                float height=Math.Max(52*Scale,ImGui.GetContentRegionAvail().Y-ImGui.GetFrameHeightWithSpacing()*2);
                if(ImGui.BeginTable("##ipc",5,ImGuiTableFlags.RowBg|ImGuiTableFlags.ScrollY,new(0,height)))
                {
                    ImGui.TableSetupScrollFreeze(0,1);
                    ImGui.TableSetupColumn("材料",ImGuiTableColumnFlags.WidthStretch);
                    foreach(string label in new[]{"目标","背包可用","预计取","仍缺"})
                        ImGui.TableSetupColumn(label,ImGuiTableColumnFlags.WidthFixed,68*Scale);
                    LedgerHeaders(5,1,2,3,4);
                    foreach(var row in report.Items)
                    {
                        ImGui.TableNextRow();ImGui.TableNextColumn();Text(Name(row.ItemId));
                        if(ImGui.IsItemHovered())ImGui.SetTooltip($"#{row.ItemId}   预计取 NQ {row.TakeNq} / HQ {row.TakeHq}");
                        if(row.Exact is {} mix)ImGui.TextWrapped($"要求 HQ {mix.RequiredHQ} · NQ {mix.RequiredNQ}");
                        ImGui.TableNextColumn();NumericCell(row.Target.ToString());
                        ImGui.TableNextColumn();NumericCell(row.Bag.ToString());
                        ImGui.TableNextColumn();NumericCell((row.TakeHq+row.TakeNq).ToString(),Aqua);
                        ImGui.TableNextColumn();NumericCell(row.Short.ToString(),row.Short>0?Amber:Aqua);
                    }
                    ImGui.EndTable();
                }
                if(Button("取消"))show=false;
                Same();
                var reason=PickupBlock();
                if(reason=="" && UnsafeWindow())reason="请先关闭其他物品操作窗口。";
                if(reason=="")reason=InventoryConflict(false);
                if(reason!="")ImGui.TextWrapped(reason);
                else if(Primary("核对并补货") && show)StartStockRequest(request);
            }
            finally{ImGui.End();}
        }
        else ImGui.End();
        if(!show)request.Stop();
    }
    private void StartStockRequest(RestockReview request)
    {
        if(!request.Check(player.ContentId,client.TerritoryType,Environment.TickCount64,
            !IpcReady || IpcConflict || request!=ipcRequest))return;
        var slots=Read(Bag,140);
        if(slots==null || !Ordered("bag"))
        {
            request.Stop();
            if(request.Quick!=null){toasts.ShowNormal("快捷取货 · 背包未就绪。");return;}
            Open();EndTour("背包格位尚未就绪，补货已停止。");return;
        }
        var batch=request.Confirm(settings,player.ContentId,client.TerritoryType,Environment.TickCount64,
            !IpcReady || IpcConflict || request!=ipcRequest,new("bag","背包",slots,DateTime.Now));
        if(batch==null)
        {
            if(request.Quick!=null)toasts.ShowNormal("快捷取货 · 背包数量或规则已变化，请重新选择。");
            return;
        }
        Remember("bag","背包",slots);
        BeginNotebook(batch,true);
        if(!Running && request.Active)
        {
            request.Stop();
            if(request.Quick!=null)toasts.ShowNormal(noteMessage==""?"未能开始取货。":noteMessage);
        }
    }
}
