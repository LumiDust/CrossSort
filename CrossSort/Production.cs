using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private const string Gbr="GatherBuddyReborn.";
    private enum Stage { Pickup, Verify, Gather, Vulcan, Artisan }
    private sealed record Proposal(ProductionPlan Plan,string Summary);
    private class RemoteRun
    {
        internal Stage Phase;
        internal string RunId="",Status="核对库存";
        internal long IdleSince;
        internal readonly PartnerProgress Progress=new();
    }
    private sealed class Production(ProductionPlan plan,bool prepareOnly,ulong owner,uint zone):RemoteRun
    {
        internal ProductionPlan Plan=plan;
        internal RecipeBatch? Kit;
        internal readonly Dictionary<uint,string> Skipped=[];
        internal bool Finished,DirectArtisan;
        internal readonly bool PrepareOnly=prepareOnly;
        internal readonly ulong Owner=owner;
        internal uint Zone=zone;
        internal long Next,Deadline;
        internal int Baseline;
        internal bool Gathered,Started;
        internal void Verify(long now)
        {
            Phase=Stage.Verify;Next=now+950;Deadline=now+45000;
            RunId="";Status="正在核对实际材料和水晶";
        }
    }
    private Proposal? proposal;
    private Production? production;
    private string productionResult="";
    private bool probeLinks;
    private string GbrCall(string channel,string arg)=>pi.GetIpcSubscriber<string,string>(Gbr+channel).InvokeFunc(arg);
    private bool Gatherable(uint id)=>pi.GetIpcSubscriber<uint,bool>(Gbr+"AutoGather.CanGather").InvokeFunc(id);
    private bool GbrIdle()=>PartnerFlag(Gbr+"Automation.IsBusy")==false;
    private bool AutomationV1()
    {
        var version=pi.GetIpcSubscriber<int>(Gbr+"Automation.ApiVersion");
        return version.HasFunction && version.InvokeFunc()==1;
    }
    private bool ApiReady()=>AutomationV1() && pi.GetIpcSubscriber<string>(Gbr+"Vulcan.GetStatus").HasFunction &&
        new[]{"Vulcan.GetPlan","Vulcan.StartList","Vulcan.GetResult"}.All(key=>pi.GetIpcSubscriber<string,string>(Gbr+key).HasFunction);
    private bool AutoGatherReady()
    {
        return AutomationV1() &&
            pi.GetIpcSubscriber<string>(Gbr+"AutoGather.GetRunStatus").HasFunction &&
            new[]{"AutoGather.StartList","AutoGather.GetResult"}
                .All(key=>pi.GetIpcSubscriber<string,string>(Gbr+key).HasFunction) &&
            pi.GetIpcSubscriber<uint,bool>(Gbr+"AutoGather.CanGather").HasFunction;
    }
    private CraftExecutor Executor(ProductionPlan plan,SupplyTree tree,bool vulcan)
    {
        var f=plan.Batch.Recipe;
        bool artisan=plan.Finals.Length==1 && tree.Crafts.Count(p=>p.Value>0)==1 && f.Id<=ushort.MaxValue &&
            player.ClassJob.RowId==data.GetExcelSheet<Recipe>().GetRow(f.Id).CraftType.RowId+8 &&
            pi.GetIpcSubscriber<ushort,int,object>("Artisan.CraftItem").HasAction && PartnerFlag("Artisan.IsBusy")==false;
        return ProductionPlan.Choose(settings.CraftEngine,artisan,vulcan);
    }
    private Proposal Propose(RecipeBatch batch,bool prepare)
    {
        if(!ApiReady() || !GbrIdle())throw new InvalidOperationException("GatherBuddy 自动化接口未就绪。");
        CurrentNeeds(batch.Recipe,true);
        var plan=ProductionPlan.Parse(batch,GbrCall("Vulcan.GetPlan",ProductionPlan.Request(batch,false)),
            (id,crystals)=>data.GetExcelSheet<Recipe>().GetRowOrDefault(id) is {} row?Formula.Read(row,crystals):null);
        var tree=plan.Calculate(noteIndex,settings);
        bool ready=settings.GatherMissing && AutoGatherReady();
        var (gather,missing)=ProductionPlan.Split(tree,noteIndex,settings,id=>ready && Gatherable(id));
        foreach(var (id,n) in plan.CrystalCost(tree))
            if(crystalBag.GetValueOrDefault(id)<n)missing[id]=n-crystalBag.GetValueOrDefault(id);
        int take=tree.Needs.Count(p=>Restock.Count(noteIndex,settings,p.Key,p.Value).Take>0);
        string summary=$"预计取料 {take} 种，补采 {gather.Count} 种，制作半成品 {tree.Crafts.Values.Count(n=>n>0)-1} 种。";
        if(MissingScope || requiresRead)summary+=" 库存未读全。";
        if(!prepare)summary+=" 制作执行器 · "+Executor(plan,tree,true)+"。";
        if(missing.Count!=0)summary+=" 预计还缺 "+Describe(missing)+"。仅备料时可补采部分原料，完整制作会先检查缺口。";
        return new(plan,summary);
    }
    private string Describe(Dictionary<uint,int> items)=>string.Join("、",items.Select(p=>$"{Name(p.Key)} ×{p.Value}"));
    private void StartProduction(Proposal choice,bool prepare)
    {
        if(!ApiReady() || !GbrIdle())throw new InvalidOperationException("请先结束已有任务。");
        var batch=choice.Plan.Batch;
        CurrentNeeds(batch.Recipe,true);
        var tree=choice.Plan.Calculate(noteIndex,settings);
        if(!prepare)Executor(choice.Plan,tree,true);
        var task=production=new(choice.Plan,prepare,character,client.TerritoryType);
        productionResult="";proposal=null;
        var needs=tree.Needs;
        bool take=needs.Any(p=>Restock.Count(noteIndex,settings,p.Key,p.Value).Take>0);
        if(take || (MissingScope || requiresRead) && batch.DirectNeeds().Needs.Any(p=>noteIndex.Stock(p.Key,settings.Rules.GetValueOrDefault(p.Key),true)<p.Value))
        {
            BeginNotebook(batch with{Pickup=needs},true);
            if(!Running && task.Phase==Stage.Pickup && production!=null)
                EndProduction(noteMessage==""?"取料未开始。":noteMessage);
        }
        else task.Verify(Environment.TickCount64);
    }

    private void EndProduction(string result)
    {
        if(production is {Kit:not null} kit)
        {
            if(kit.Skipped.Count>0)result+=" · 跳过 "+string.Join("、",kit.Skipped.Take(4).Select(p=>Name(p.Key)+"（"+p.Value+"）"));
            ReturnToKits(result);
        }
        production=null;productionResult=result;nextRead=noteRefresh=0;
        noteNeeds=null;noteMessage=result;
        log.Information("CrossSort 联动结束。"+result);
    }
    private void CancelProduction()
    {
        if(production is not {} t)return;
        EndProduction(CancelRemote(t));
    }
    private string CancelRemote(RemoteRun t)
    {
        string status="已取消后续联动。";
        if(t.Phase is Stage.Gather or Stage.Vulcan)
        {
            status+="外部任务未确认停止，请在对应插件查看。";
            try
            {
                bool gather=t.Phase==Stage.Gather;
                string key=gather?"AutoGather.GetRunStatus":"Vulcan.GetStatus";
                var current=JsonSerializer.Deserialize<JsonElement>(pi.GetIpcSubscriber<string>(Gbr+key).InvokeFunc());
                if(current.GetProperty("active").GetBoolean() && current.GetProperty("runId").GetString()==t.RunId &&
                    PartnerFlag(Gbr+(gather?"AutoGather.Stop":"Vulcan.Stop"))==true)
                    status="已请求停止本次任务，后续联动已取消。";
            }
            catch(Exception e){log.Warning(e,"无法确认外部任务归属，未继续操作");}
        }
        else if(t.Phase==Stage.Artisan)status+="已提交的制作请在 Artisan 停止。";
        return status;
    }
    private void DrawProduction()
    {
        if(production==null && native?.Gathering==null && productionResult=="")return;
        if(ImGui.Begin("跨仓备料###CrossSortProduction",ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoSavedSettings))
        {
            ImGui.PushTextWrapPos(400*Scale);
            if(native?.Gathering is {} gather)
            {
                Text("Artisan 清单备料");
                Text(gather.Status);
                if(Button("停止补采和后续制作"))StopTasks("用户停止。");
            }
            else if(production is {} task)
            {
                Text(task.Kit!=null?task.Plan.Batch.FromKit?"物资清单 · 核对成品":$"物资清单 · {task.Plan.Finals.Length} 种 · 共 {task.Plan.Finals.Sum(b=>b.Times)} 次":
                    $"{Name(task.Plan.Batch.Recipe.Product)}   × {task.Plan.Batch.Times} 次");
                Text(task.Status);
                if(Button(task.Phase==Stage.Artisan?"停止跟踪（制作请在 Artisan 停止）":"停止联动"))CancelProduction();
            }
            else {Text(productionResult);if(Button("知道了"))productionResult="";}
            ImGui.PopTextWrapPos();
        }
        ImGui.End();
    }
    private void PollProduction(IFramework _)
    {
        if(probeLinks && client.IsLoggedIn && character!=0 && !demo)
        {
            probeLinks=false;
            try
            {
                Partners(true);
                log.Information("CrossSort 上架模块自检 · DR 自动管理雇员 · "+(DrPricing() switch{true=>"已启用",false=>"未启用",_=>"未检测到"}));
                log.Information($"CrossSort 联动自检 自动化v1={ApiReady()} 空闲={GbrIdle()} Artisan制作={pi.GetIpcSubscriber<ushort,int,object>("Artisan.CraftItem").HasAction}");
            }
            catch(Exception e){log.Warning(e,"CrossSort 联动接口暂不可用");}
        }
        if(production is not {} task)return;
        long now=Environment.TickCount64;
        if(now<task.Next)return;
        task.Next=now+650;
        try
        {
            if(task.Phase==Stage.Pickup && Running && bellTransit!=null && character==task.Owner &&
               !demo && error=="" && LoadingTransfer(player.ContentId,now))return;
            if(demo || !client.IsLoggedIn || character!=task.Owner || player.ContentId!=task.Owner || error!="" ||
               condition[ConditionFlag.LoggingOut]){EndProduction("角色或插件状态改变，已取消后续联动。");return;}
            if(task.Phase==Stage.Pickup)
            {
                if(!Running)EndProduction("补货中断，未启动采集或制作。");
                return;
            }
            if(Running || sortDialog){EndProduction("正在操作仓库，已取消后续联动。");return;}
            if(condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51))return;
            if(task.Phase==Stage.Artisan){PollArtisan(task,now);return;}
            if(task.Phase is Stage.Gather or Stage.Vulcan){PollRemote(task,now);return;}
            if(!task.Gathered && task.Zone!=client.TerritoryType)
            {EndProduction("取料后场景发生变化，已停止。");return;}
            if(now>task.Deadline){EndProduction("未能确认角色空闲，未启动下一步。");return;}
            if(BellOpen() || UnsafeWindow() || BlockingReason()!="")
            {task.Status="等待角色和插件空闲，请结束当前操作或下坐骑。";return;}
            if(task.Kit!=null && (task.Plan.Batch.FromKit || task.Finished)){PlanKitProduction(task,now);return;}
            if(!task.DirectArtisan && !GbrIdle() || Partners(true).Block!=""){task.Status="等待采集与制作插件空闲";return;}
            if(task.Kit==null && Visible("RecipeNote") && SelectedFormula()?.Id!=task.Plan.Batch.Recipe.Id)
            {EndProduction("配方已切换，已停止。");return;}
            VerifyProduction(task,now);
        }
        catch(Exception e)
        {
            log.Warning(e,"CrossSort 联动中断，未自动重发");
            EndProduction("联动中断，未重试。"+e.Message+" 请在对应插件确认任务状态。");
        }
    }

    private void VerifyProduction(Production task,long now)
    {
        if(!task.DirectArtisan && !ApiReady())throw new InvalidOperationException("GatherBuddy 接口已变化。");
        var plan=task.Plan;
        var batch=plan.Batch;
        var f=batch.Recipe;
        var slots=Read(Bag,140)??throw new InvalidOperationException("背包读取失败。");
        Remember("bag","背包",slots);
        var stock=new StockIndex([stores["bag"]],_=>true);
        var tree=plan.Calculate(stock,settings);
        if(task.Kit is {} kit)
        {
            CheckKitIngredients(kit,tree);
            foreach(var b in plan.Finals)
            {
                uint id=b.Recipe.Product;
                int gap=Restock.Count(stock,settings,id,kit.Pickup![id],kit.Mix?.GetValueOrDefault(id)).Short;
                if(b.Recipe.Crafts(gap,0)!=b.Times)throw new InvalidOperationException("成品缺口已变化，未提交过期的制作清单。");
            }
        }
        string request=ProductionPlan.ListRequest(plan.Finals,true);
        if(!task.DirectArtisan)plan.CheckExecutionPlan(tree,GbrCall("Vulcan.GetPlan",request));
        bool canGather=settings.GatherMissing && AutoGatherReady() && GbrIdle();
        var (gather,missing)=ProductionPlan.Split(tree,stock,settings,id=>canGather && Gatherable(id));
        if(!task.PrepareOnly)
        {
            var crystals=plan.CrystalCost(tree);
            foreach(ref readonly var item in inventory.GetInventoryItems(GameInventoryType.Crystals))
                if(!item.IsEmpty && crystals.ContainsKey(item.BaseItemId))crystals[item.BaseItemId]-=(int)item.Quantity;
            foreach(var (id,n) in crystals.Where(x=>x.Value>0))missing[id]=n;
        }
        task.Kit?.Approval?.Check(tree,gather,stock);
        var executor=task.PrepareOnly?CraftExecutor.Auto:Executor(plan,tree,!task.DirectArtisan);
        if(ProductionPlan.MayGather(task.PrepareOnly,task.Gathered,gather.Count,missing.Count))
        {
            StartRemote(task,true,ProductionPlan.GatherRequest(gather));
            return;
        }
        if(!task.PrepareOnly && !task.Gathered && missing.Count>0)
        {EndProduction("缺少无法自动补齐的材料或水晶 · "+Describe(missing)+"。未启动采集或制作。");return;}
        foreach(var (id,n) in gather)missing[id]=n-stock.Stock(id);
        if(missing.Count>0){EndProduction("仍缺 "+Describe(missing)+"，未启动制作。");return;}
        if(task.PrepareOnly){EndProduction("已核对背包，原料已齐。");return;}
        var craft=pi.GetIpcSubscriber<ushort,int,object>("Artisan.CraftItem");
        if(executor==CraftExecutor.Artisan)
        {
            task.Baseline=ProductCount(slots,f.Product);
            task.Phase=Stage.Artisan;task.Deadline=now+20000;task.Status="已交给 Artisan，等待制作结果。";
            craft.InvokeAction((ushort)f.Id,batch.Times);
        }
        else if(task.DirectArtisan)EndProduction("当前职业或 Artisan 状态已变化，未启动制作。");
        else StartRemote(task,false,request);
    }

    private static int ProductCount(Stack?[] bag,uint product)=>bag.OfType<Stack>().Where(x=>x.Id==product).Sum(x=>x.Count);
    private void PollArtisan(Production task,long now)
    {
        var batch=task.Plan.Batch;
        var busy=PartnerFlag("Artisan.IsBusy");
        if(busy==null){EndProduction("Artisan 无响应，无法确认制作结果。");return;}
        if(busy==true)
        {
            task.Started=true;task.IdleSince=0;
            var live=Read(Bag,140);
            string count=live==null?"":$" · 已新增 {Math.Max(0,ProductCount(live,batch.Recipe.Product)-task.Baseline)} 个";
            task.Status=task.Progress.Observe("Artisan 制作中"+count,now);return;
        }
        if(task.IdleSince==0)task.IdleSince=now;
        if(now-task.IdleSince<3000)return;
        var slots=Read(Bag,140)??throw new InvalidOperationException("背包未就绪。");
        int gained=ProductCount(slots,batch.Recipe.Product)-task.Baseline;
        int target=batch.Times*batch.Recipe.Yield;
        if(gained>=target)CompleteCraft(task,now,$"Artisan 制作后背包新增 {gained} 个，目标 {target} 个。");
        else if(task.Started || now>task.Deadline)EndProduction($"未确认完成。背包净增 {gained} 个，目标 {target} 个。未重发。");
    }
    private void StartRemote(RemoteRun task,bool gather,string request)
    {
        if(gather && !settings.GatherMissing)throw new InvalidOperationException("自动补采已关闭。");
        string channel=gather?"AutoGather":"Vulcan";
        var reply=ProductionPlan.Reply(GbrCall(channel+".StartList",request));
        string? id=reply.GetProperty("runId").GetString();
        if(string.IsNullOrWhiteSpace(id))throw new InvalidOperationException("未返回任务编号。");
        task.RunId=id;task.Phase=gather?Stage.Gather:Stage.Vulcan;
        task.Status=gather?"GatherBuddy 正在补采缺料":"Vulcan 正在执行制作清单";
        task.IdleSince=0;
        log.Information($"CrossSort 已提交 {channel} 联动任务 {id}");
        if(gather && reply.GetProperty("rejected").GetArrayLength()>0)
            throw new InvalidOperationException("部分采集目标被拒绝。"+CancelRemote(task));
    }
    private void PollRemote(Production task,long now)
    {
        if(!RemoteComplete(task,now))return;
        if(task.Phase==Stage.Vulcan){CompleteCraft(task,now,"Vulcan 已回报全部制作目标完成。");return;}
        task.Gathered=true;task.Verify(now);
    }
    private bool RemoteComplete(RemoteRun task,long now)
    {
        bool gather=task.Phase==Stage.Gather;
        string channel=gather?"AutoGather":"Vulcan";
        var status=JsonSerializer.Deserialize<JsonElement>(pi.GetIpcSubscriber<string>(
            Gbr+(gather?"AutoGather.GetRunStatus":"Vulcan.GetStatus")).InvokeFunc());
        if(status.GetProperty("active").GetBoolean() && status.TryGetProperty("runId",out var active) && active.GetString()==task.RunId)
        {
            task.IdleSince=0;
            task.Status=task.Progress.Observe(gather?"GatherBuddy 补采中，剩余 "+string.Join("、",status.GetProperty("items").EnumerateArray()
                .Where(p=>p.GetProperty("remaining").GetInt32()>0).Select(p=>p.GetProperty("name").GetString()+" ×"+p.GetProperty("remaining").GetInt32())):
                $"Vulcan 制作进度 {status.GetProperty("queueIndex").GetInt32()} / {status.GetProperty("queueCount").GetInt32()}",now);
            return false;
        }
        var result=JsonSerializer.Deserialize<JsonElement>(GbrCall(channel+".GetResult",task.RunId));
        if(!result.GetProperty("ok").GetBoolean())
        {
            if(task.IdleSince==0)task.IdleSince=now;
            if(now-task.IdleSince>8000)throw new InvalidOperationException("外部任务结果未确认，已停止后续步骤。");
            return false;
        }
        if(!ProductionPlan.Successful(result,task.RunId,gather))
            throw new InvalidOperationException(channel+" 已中断或未达目标，未重试。");
        return true;
    }
}
