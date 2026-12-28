using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private CraftStatus links;
    private long nextPartnerCheck,linkHoldUntil,noticeUntil;
    private string linkNotice="";
    private Dictionary<int,string>? artisanLists;
    private HashSet<uint>? gatherItems,fishItems;
    private PartnerOrder? order;
    private uint orderRecipe;
    private ulong orderOwner;
    private uint orderZone;
    private bool orderRequested;
    private bool CommandAvailable(string cmd)=>commands.Commands.ContainsKey(cmd);
    private bool? PartnerFlag(string channel)
    {
        try
        {
            var gate=pi.GetIpcSubscriber<bool>(channel);
            return gate.HasFunction?gate.InvokeFunc():null;
        }
        catch(Exception){return null;} // The remote plugin can be unloaded independently.
    }
    private CraftStatus Partners(bool force=false)
    {
        long now=Environment.TickCount64;
        if(!force && now<nextPartnerCheck)return links;
        nextPartnerCheck=now+1000;
        bool artisan=CommandAvailable("/artisan"),gather=CommandAvailable("/gatherbuddy");
        var current=new CraftStatus(artisan,CommandAvailable("/vulcan"),gather,
            artisan?PartnerFlag("Artisan.IsBusy"):null,
            gather?PartnerFlag(Gbr+"Automation.IsBusy")??PartnerFlag(Gbr+"IsAutoGatherEnabled"):null);
        if(current.Artisan!=links.Artisan || current.Vulcan!=links.Vulcan || current.Gather!=links.Gather)
            log.Information($"CrossSort 制作联动 Artisan={current.Artisan} 忙碌接口={current.ArtisanBusy.HasValue} Vulcan={current.Vulcan} GatherBuddy={current.Gather} 采集状态接口={current.Gathering.HasValue}");
        return links=current;
    }
    private string InventoryConflict(bool force=true)
    {
        if(Environment.TickCount64<linkHoldUntil)return "刚提交了外部任务，请稍后再操作。";
        string busy=Partners(force).Busy;
        return busy.Length==0?"":busy+"，请先暂停对应任务再操作仓库。";
    }
    private void Notice(string message)
    {
        linkNotice=message;noticeUntil=Environment.TickCount64+5500;
    }
    private void ShowLinkNotice()
    {
        if(Environment.TickCount64<noticeUntil)ImGui.TextWrapped(linkNotice);
    }
    private bool SendLinked(string cmd)
    {
        try
        {
            if(!demo && !Running && !sortDialog && character!=0 && character==player.ContentId &&
                CommandAvailable(cmd.Split(' ')[0]) && commands.ProcessCommand(cmd))return true;
        }
        catch(Exception e){log.Warning(e,"CrossSort 无法提交联动命令");}
        Notice("联动不可用，请检查对应插件是否启用。");
        return false;
    }
    private SourceType IngredientSource(uint id)
    {
        gatherItems??=data.GetExcelSheet<GatheringItem>().Select(x=>x.Item.RowId).Where(x=>x>0).ToHashSet();
        if(gatherItems.Contains(id))return SourceType.Collect;
        fishItems??=data.GetExcelSheet<FishParameter>().Select(x=>x.Item.RowId).Where(x=>x>0).ToHashSet();
        if(fishItems.Contains(id))return SourceType.Fish;
        return Recipes.ContainsKey(id)?SourceType.Craft:SourceType.Other;
    }
    private void RequestOrder(PartnerOrder next,uint recipe)
    {
        if(!next.Valid || demo || Running || sortDialog || production!=null)return;
        proposal=null;
        if(next.Linked)
        {
            try
            {
                if(noteFormula?.Id!=recipe || Partners(true).Block!="") {Notice("请先确认制作和采集插件空闲。");return;}
                proposal=Propose(new(noteFormula,next.Count),next.Partner==CraftPartner.Prepare);
            }
            catch(Exception e){Notice("无法试算。"+e.Message);return;}
        }
        order=next;orderRecipe=recipe;orderOwner=character;orderZone=client.TerritoryType;
        orderRequested=true;
    }
    private void ClearPartnerOrder()
    {
        order=null;orderRequested=false;artisanLists=null;linkNotice="";noticeUntil=0;
    }
    private string OrderProblem(PartnerOrder task,bool final)
    {
        if(demo || Running || sortDialog || !client.IsLoggedIn || character==0 || character!=orderOwner ||
            player.ContentId!=orderOwner || client.TerritoryType!=orderZone || !task.Valid)return "角色或操作状态发生变化，请重新选择。";
        if(orderRecipe!=0 && (!Visible("RecipeNote") || SelectedFormula()?.Id!=orderRecipe))return "配方已改变，请重新选择。";
        if(orderRecipe!=0 && task.Craft && (task.Count!=noteTimes || task.Recipe!=orderRecipe))
            return "制作次数已改变，请重新选择。";
        if(BellOpen() || UnsafeWindow() || BlockingReason()!="")return "请先结束当前操作。";
        if(Environment.TickCount64<linkHoldUntil)return "已提交操作，请稍后再试。";
        var state=Partners(final);
        if(state.Block!="")return state.Block+"，请先确认其他插件空闲。";
        if(task.Linked)
        {
            if(proposal==null || production!=null || !state.Vulcan || !state.Gather)return "联动接口不可用。";
        }
        else if(task.Partner==CraftPartner.Artisan)
        {
            if(!state.Artisan || task.Recipe>ushort.MaxValue)return "Artisan 不可用。";
            if(CurrentNeeds(noteFormula!,final).Craftable<task.Count)return "背包材料或水晶不足，请先补齐。";
        }
        else if(!CommandAvailable(task.Command.Split(' ')[0]))return "对应插件未启用。";
        return "";
    }
    private void DispatchOrder(PartnerOrder task)
    {
        try
        {
            var problem=OrderProblem(task,true);
            if(problem!=""){Notice(problem);return;}
            if(task.Linked){StartProduction(proposal!,task.Partner==CraftPartner.Prepare);return;}
            if(task.Partner==CraftPartner.Artisan)
            {
                var ipc=pi.GetIpcSubscriber<ushort,int,object>("Artisan.CraftItem");
                if(!ipc.HasAction){Notice("Artisan 未提供制作接口。");return;}
                ipc.InvokeAction(checked((ushort)task.Recipe),task.Count);
            }
            else if(!SendLinked(task.Command))return;
            linkHoldUntil=Environment.TickCount64+3500;
            Notice("已提交给 "+(task.Craft?task.Partner.ToString():"GatherBuddy")+"，进度和停止操作请在对应插件查看。");
        }
        catch(Exception e){if(task.Linked)production=null;Notice("未继续联动。"+e.Message);log.Warning(e,"CrossSort 联动请求未确认");}
    }
    private void OrderDialog()
    {
        if(order is not {} task)return;
        const string title="确认联动###CrossSortPartner";
        if(orderRequested){orderRequested=false;ImGui.OpenPopup(title);}
        ImGui.SetNextWindowSize(new Vector2(Math.Min(420*Scale,ImGui.GetIO().DisplaySize.X-12),0));
        if(!ImGui.BeginPopupModal(title,ImGuiWindowFlags.AlwaysAutoResize))return;
        try
        {
            StockIcon(task.Item);
            ImGui.TextColored(Gold,task.Craft?$"{task.Name}   {task.Count} 次   产出 {task.Count*task.Yield} 个":
                $"{task.Name}   预计缺 {task.Count} 个");
            string label=task.Partner switch
            {
                CraftPartner.FullRun=>settings.GatherMissing?"确认补货、采集并制作":"确认补货并制作",
                CraftPartner.Prepare=>settings.GatherMissing?"确认补货并采集":"确认取料",
                CraftPartner.Artisan=>"交给 Artisan 制作",
                CraftPartner.Vulcan=>"交给 Vulcan 执行",
                _=>"启动 GatherBuddy 寻路"
            };
            ImGui.TextWrapped(task.Partner switch
            {
                CraftPartner.FullRun or CraftPartner.Prepare=>proposal?.Summary+"\n从所选雇员和鸟包取料。"+
                    (settings.GatherMissing?"由 GatherBuddy 补采缺口，可能临时暂停其他采集清单。":"自动补采已关闭。")+
                    "可能传送、消耗金币和换装，不会购买。"+
                    (task.Partner==CraftPartner.Prepare?"只备原料，不制作。":"材料齐全后按执行器设置制作，消耗材料和水晶。"),
                CraftPartner.Artisan=>"按当前配方和次数启动制作，消耗背包中的材料和水晶。使用 Artisan 的制作设置。",
                CraftPartner.Vulcan=>"将整个配方交给 Vulcan，可能触发采集、传送、换装和制作。Vulcan 会按自身设置核算库存，跨仓整理不会同步补货。",
                _=>"GatherBuddy 会按物品名执行你的采集宏，可能传送、消耗金币或换装。缺口仅作提示，未启用自动采集清单。"
            });
            if(task.Linked && proposal is {} p)
            {
                var tree=p.Plan.Calculate(noteIndex,settings);
                DrawCost(tree,noteIndex,task.Item,task.Count*task.Yield,true);
            }
            string reason=OrderProblem(task,false);
            if(reason!="")ImGui.TextColored(Amber,reason);
            if(Button("取消")){order=null;ImGui.CloseCurrentPopup();return;}
            Same();ImGui.BeginDisabled(reason!="");bool confirm=Primary(label);ImGui.EndDisabled();
            if(confirm){order=null;ImGui.CloseCurrentPopup();DispatchOrder(task);}
        }
        finally{ImGui.EndPopup();}
    }

    private void IngredientAction(uint id,int amount,uint recipe)
    {
        if(amount<=0 || demo){ImGui.TextDisabled("—");return;}
        ImGui.PushID((int)id);
        var kind=IngredientSource(id);
        bool fish=kind==SourceType.Fish;
        string label=kind switch
        {
            SourceType.Collect=>"采集",SourceType.Fish=>"钓鱼",SourceType.Craft=>"配方",_=>"其他"
        };
        if(ImGui.SmallButton(label+" …"))ImGui.OpenPopup("##ingredientRoutes");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("查看获取方式、复制名称或转到库存");
        if(ImGui.BeginPopup("##ingredientRoutes"))
        {
            ImGui.TextColored(Gold,$"{Name(id)}   预计缺 {amount}");
            if(kind is SourceType.Collect or SourceType.Fish && Partners().Gather &&
                ImGui.MenuItem(fish?"GatherBuddy · 前往钓场…":"GatherBuddy · 前往采集…"))
                RequestOrder(new(fish?CraftPartner.Fish:CraftPartner.Gather,id,Name(id),amount),recipe);
            if(ImGui.MenuItem(kind==SourceType.Craft?"查看配方与库存":"查找库存")){Open();LookUp(id);}
            if(ImGui.MenuItem("复制物品名"))ImGui.SetClipboardText(Name(id));
            if(Partners().Vulcan)
            {
                if(CommandAvailable("/vvendor") && ImGui.MenuItem("复制名称并打开 Vulcan 商店"))
                {ImGui.SetClipboardText(Name(id));SendLinked("/vvendor");}
                if(!Info(id).Untradable && CommandAvailable("/vulcanmb") && ImGui.MenuItem("复制名称并打开 Vulcan 市场"))
                {ImGui.SetClipboardText(Name(id));SendLinked("/vulcanmb");}
            }
            ImGui.EndPopup();
        }
        ImGui.PopID();
    }

    private void PartnerBar(RecipeBatch batch,RecipeNeeds needs,bool incomplete)
    {
        var status=Partners();
        var f=batch.Recipe;
        var task=new PartnerOrder(CraftPartner.Vulcan,f.Product,Name(f.Product),batch.Times,f.Id,f.Yield);
        if(status.Vulcan && status.Gather)
        {
            if(Primary("联动备料制作…"))RequestOrder(task with{Partner=CraftPartner.FullRun},f.Id);
            Same();
        }
        ImGui.BeginDisabled(!status.Artisan);
        if(Button("Artisan"))
        {
            artisanLists=null;
            try
            {
                var gate=pi.GetIpcSubscriber<Dictionary<int,string>>("Artisan.GetLists");
                if(gate.HasFunction)artisanLists=new(gate.InvokeFunc());
            }
            catch(Exception e){log.Warning(e,"CrossSort 无法读取 Artisan 清单");}
            ImGui.OpenPopup("##artisan");
        }
        ImGui.EndDisabled();
        if(ImGui.BeginPopup("##artisan"))
        {
            ImGui.TextColored(Gold,needs.Craftable>=batch.Times?$"背包可做 {needs.Craftable} 次":"请先补齐材料和水晶");
            if(ImGui.MenuItem($"制作 {batch.Times} 次…","",false,needs.Craftable>=batch.Times && f.Id<=ushort.MaxValue))
                RequestOrder(task with{Partner=CraftPartner.Artisan},f.Id);
            if(ImGui.MenuItem("打开制作清单"))SendLinked("/artisan lists");
            if(artisanLists is {Count:>0})
            {
                ImGui.Separator();
                if(ImGui.BeginChild("##savedLists",new Vector2(235*Scale,Math.Min(6,artisanLists.Count)*ImGui.GetFrameHeightWithSpacing()),false))
                    foreach(var (id,name) in artisanLists.OrderBy(p=>p.Value))
                        if(ImGui.Selectable(name+"###list"+id))SendLinked("/artisan lists "+id);
                ImGui.EndChild();
            }
            ImGui.EndPopup();
        }
        Same();ImGui.BeginDisabled(!status.Vulcan);
        if(Button("Vulcan"))ImGui.OpenPopup("##vulcan");
        ImGui.EndDisabled();
        if(ImGui.BeginPopup("##vulcan"))
        {
            ImGui.TextColored(Gold,task.Teamcraft);
            if(ImGui.MenuItem("复制成品清单 · Teamcraft")){ImGui.SetClipboardText(task.Teamcraft);Notice("已复制成品数量，在 Vulcan 选择「从 Teamcraft 导入」。");}
            if(ImGui.MenuItem("显示 / 隐藏制作清单"))SendLinked("/vulcan");
            if(ImGui.MenuItem("交给 Vulcan 采集并制作…"))RequestOrder(task,f.Id);
            ImGui.EndPopup();
        }
        Same();ImGui.BeginDisabled(!status.Gather);
        if(Button("GatherBuddy"))ImGui.OpenPopup("##gather");
        ImGui.EndDisabled();
        if(ImGui.BeginPopup("##gather"))
        {
            if(status.Vulcan && ImGui.MenuItem(settings.GatherMissing?"按配方取料并批量补采…":"按配方取料…"))
                RequestOrder(task with{Partner=CraftPartner.Prepare},f.Id);
            ImGui.TextColored(Gold,"可采集的缺料");
            int n=0;
            foreach(var (id,d) in needs.Items)
            {
                if(d.Short==0 || incomplete)continue;
                var kind=IngredientSource(id);
                if(kind is not (SourceType.Collect or SourceType.Fish))continue;
                n++;
                if(ImGui.MenuItem($"{Name(id)} ×{d.Short} …###g{id}"))
                    RequestOrder(new(kind==SourceType.Fish?CraftPartner.Fish:CraftPartner.Gather,id,Name(id),d.Short),f.Id);
            }
            if(n==0)ImGui.TextDisabled(incomplete?"请先核对所选仓库":"当前没有可采集的缺料");
            if(ImGui.MenuItem("显示 / 隐藏采集窗口"))SendLinked("/gatherbuddy");
            ImGui.EndPopup();
        }
        Same();ImGui.BeginDisabled(needs.Short==0 || incomplete);
        if(Button("复制缺料")){ImGui.SetClipboardText(needs.MissingText(Name));Notice("已复制扣除背包和可取库存后的材料缺口。");}
        ImGui.EndDisabled();
        if(status.Block!=""){Same();ImGui.TextColored(Amber,status.Block);}
    }
}
