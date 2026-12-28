using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly HttpClient advisorHttp=AdvisorClient.CreateHttp();
    private string adviceText="",adviceMessage="",advisorStatus="";
    private bool adviceRequested,onlineAdvice;
    private AdviceContext? advice,previousAdvice;
    private AdviceContext.Preview? advicePreview;
    private Task<AdvisorClient.Answer>? adviceTask,probeTask;
    private CancellationTokenSource? adviceCancel,probeCancel;
    private string? advisorUrl;
    private string advisorModel="",advisorKey="";
    private string[] advisorModels=[];
    private string modelFilter="";
    private bool advisorEnable,clearAdvisorKey;

    private static void CancelAdvisor(ref CancellationTokenSource? source)
    {
        source?.Cancel();source?.Dispose();source=null;
    }
    private void DiscardAdvice()
    {
        if(advice!=null)proposalSource=null;
        CancelAdvisor(ref adviceCancel);
        adviceRequested=onlineAdvice=false;
        adviceTask=null;advice=previousAdvice=null;advicePreview=null;adviceMessage="";
    }
    private void LeaveAdvisorSettings()
    {
        ClearProbe();
        advisorUrl=null;advisorKey="";
        clearAdvisorKey=false;
    }
    private void ResetAdvisor()
    {
        DiscardAdvice();LeaveAdvisorSettings();adviceText="";
    }
    private void ClearProbe(bool keepList=false)
    {
        CancelAdvisor(ref probeCancel);probeTask=null;advisorStatus="";
        if(!keepList){advisorModels=[];modelFilter="";}
    }
    private void StartProbe(bool listing)
    {
        var candidate=AdvisorCandidate(listing);
        if(candidate==null)return;
        ClearProbe(true);
        probeCancel=new();
        var client=new AdvisorClient(advisorHttp);
        advisorStatus=listing?"正在获取模型列表…":"正在测试，仅发送测试文本…";
        probeTask=listing?client.Models(candidate,probeCancel.Token):client.Ask(candidate,null,probeCancel.Token);
    }
    private void SetProvider(AdvisorProvider? preset)
    {
        ClearProbe();
        advisorUrl=preset?.BaseUrl??"";
        advisorModel=preset?.Models.FirstOrDefault()??"";
        advisorKey="";clearAdvisorKey=false;
    }
    private void DrawProvider(float width)
    {
        var preset=AdvisorProvider.Find(advisorUrl!);
        ImGui.TextColored(Gold,"提供商");
        ImGui.SetNextItemWidth(width);
        if(ImGui.BeginCombo("##advisorProvider",preset?.Name??"自定义 · OpenAI 兼容"))
        {
            foreach(var p in AdvisorProvider.All)
                if(ImGui.Selectable(p.Name,p==preset))SetProvider(p);
            if(ImGui.Selectable("自定义 · OpenAI 兼容",preset==null) && preset!=null)SetProvider(null);
            ImGui.EndCombo();
        }
        preset=AdvisorProvider.Find(advisorUrl!);
        if(preset!=null)
        {
            if(preset.Website!="")
            {
                Flow("官网");if(ImGui.SmallButton("官网"))Dalamud.Utility.Util.OpenLink(preset.Website);
            }
            ImGui.TextWrapped(preset.Help);
        }
        Text("接口地址   ·   Chat Completions");ImGui.SetNextItemWidth(width);
        if(ImGui.InputTextWithHint("##advisorUrl","https://example.com/v1 或完整的聊天接口",ref advisorUrl!,512))
        {
            ClearProbe();
            if(advisorKey!="")advisorStatus="地址已修改，请重新填写密钥。";
            advisorKey="";clearAdvisorKey=false;
        }
    }
    private void DrawModel(float width)
    {
        string[] models=advisorModels.Length>0?advisorModels:AdvisorProvider.Find(advisorUrl!)?.Models??[];
        Text("模型 ID");ImGui.SetNextItemWidth(Math.Max(100*Scale,width-107*Scale));
        if(ImGui.InputTextWithHint("##advisorModel","手填模型 ID 或获取后选择",ref advisorModel,160))ClearProbe(true);
        if(models.Length>0)
        {
            Same();ImGui.SetNextItemWidth(100*Scale);
            if(ImGui.BeginCombo("##advisorModels",advisorModels.Length==0?"预设模型":$"选择 {models.Length}",ImGuiComboFlags.HeightLarge))
            {
                if(ImGui.IsWindowAppearing())modelFilter="";
                ImGui.SetNextItemWidth(260*Scale);
                if(models.Length>10)ImGui.InputTextWithHint("##modelSearch","搜索模型",ref modelFilter,96);
                foreach(string id in models)
                {
                    if(!id.Contains(modelFilter,StringComparison.OrdinalIgnoreCase))continue;
                    if(ImGui.Selectable(id,id==advisorModel)){advisorModel=id;ClearProbe(true);}
                }
                ImGui.EndCombo();
            }
        }
    }
    private void DrawAdvisorSettings()
    {
        if(advisorUrl==null)
        {
            var defaultProvider=AdvisorProvider.All[0];
            advisorUrl=config.Advisor.Endpoint==""?defaultProvider.BaseUrl:
                AdvisorProvider.Find(config.Advisor.Endpoint)?.BaseUrl??config.Advisor.Endpoint;
            advisorModel=config.Advisor.Endpoint==""?defaultProvider.Models[0]:config.Advisor.Model;
            advisorEnable=config.Advisor.Enabled;
        }
        if(probeTask is {IsCompleted:true} test)
        {
            if(test.Result.Models is {} models)
            {
                advisorModels=models;modelFilter="";
                if(advisorModel=="" && models.Length==1)advisorModel=models[0];
                advisorStatus=$"已获取 {models.Length} 个模型。请在模型 ID 右侧选择文本对话模型。";
            }
            else advisorStatus=test.Result.Error is {Length:>0} issue?issue:"接口已响应。测试不会保存设置。";
            probeTask=null;CancelAdvisor(ref probeCancel);
        }
        ImGui.TextColored(Gold,"AI 建议   ·   全角色共用");
        ImGui.TextWrapped("关闭时使用本地分析，支持「把染料和绝武放到鸟包」「魔晶石 → 雇员2」等简单指令。多条要求用分号隔开。");
        ImGui.Spacing();
        ImGui.Checkbox("一键分析时使用我的 AI 接口",ref advisorEnable);
        ImGui.TextWrapped("启用后，点击分析会向所填服务发送要求、参与仓库代号、容量和分类格数。雇员名会替换为代号。请勿在要求中填写隐私信息。调用可能产生费用。");
        ImGui.Spacing();ImGui.Separator();ImGui.Spacing();
        float width=Math.Min(600*Scale,ImGui.GetContentRegionAvail().X);
        DrawProvider(width);
        Text("API 密钥");ImGui.SetNextItemWidth(width);
        bool stored=config.Advisor.Secret!="";
        bool same=stored && (config.Advisor.Endpoint==advisorUrl || config.Advisor.Endpoint==advisorUrl.TrimEnd('/')+"/chat/completions");
        string hint=same && !clearAdvisorKey?"已保存，留空沿用":stored?"填写新密钥，或勾选清除后留空":"填写当前提供商的密钥，本机服务可留空";
        if(ImGui.InputTextWithHint("##advisorKey",hint,ref advisorKey,1024,ImGuiInputTextFlags.Password))
        {clearAdvisorKey=false;ClearProbe();}
        if(stored && ImGui.Checkbox("清除已保存的密钥",ref clearAdvisorKey))
        {if(clearAdvisorKey)advisorKey="";ClearProbe();}
        ImGui.TextWrapped("仅保存一套连接，密钥由 Windows 当前账户加密。更换地址需重新填写。");
        DrawModel(width);
        ImGui.Spacing();
        bool save=Primary("保存设置");
        if(probeTask!=null)
        {
            Flow("取消请求");if(Button("取消请求")){ClearProbe(true);advisorStatus="请求已取消。";}
        }
        else
        {
            Flow("获取模型");if(Button("获取模型"))StartProbe(true);
            if(ImGui.IsItemHovered())ImGui.SetTooltip("仅向当前接口请求模型列表，不上传库存，也不会替换已有模型 ID。");
            Flow("测试连接");if(Button("测试连接"))StartProbe(false);
        }
        Flow("返回整理预览");if(Button("返回整理预览"))Navigate(0);
        if(save)
        {
            var prior=config.Advisor;
            var candidate=!advisorEnable && string.IsNullOrWhiteSpace(advisorUrl) && (!stored || clearAdvisorKey) && advisorKey==""
                ?new AdvisorSettings():AdvisorCandidate();
            if(candidate!=null)
            {
                CancelAdvisor(ref probeCancel);probeTask=null;
                try
                {
                    config.Advisor=candidate;
                    pi.SavePluginConfig(config);
                    DiscardAdvice();advisorKey="";advisorUrl=null;clearAdvisorKey=false;
                    advisorStatus=candidate.Enabled?"已保存。下次点击一键分析时使用 AI。":"已保存。当前使用本地分析。";
                }
                catch(Exception){config.Advisor=prior;advisorStatus="保存失败，原设置仍然有效。";}
            }
        }
        if(advisorStatus!="")ImGui.TextWrapped(advisorStatus);
    }
    private AdvisorSettings? AdvisorCandidate(bool listing=false)
    {
        try{return AdvisorSettings.Create(config.Advisor,advisorEnable,advisorUrl??"",advisorModel,advisorKey,clearAdvisorKey,listing);}
        catch(InvalidOperationException e){advisorStatus=e.Message;}
        catch(Exception){advisorStatus="无法加密保存密钥，请检查当前 Windows 账户。";}
        return null;
    }
    private bool AdviceBar()
    {
        bool online=config.Advisor.Enabled && !demo;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold,online?"AI 建议":"本地建议");
        Same();
        float w=ImGui.GetContentRegionAvail().X;
        ImGui.SetNextItemWidth(Math.Max(120*Scale,w-190*Scale));
        ImGui.InputTextWithHint("##advice","写下存放要求，如「染料和绝武放到鸟包」 · 留空自动分析",ref adviceText,1024);
        if(ImGui.IsItemHovered())ImGui.SetTooltip("示例  魔晶石 → 雇员2；新建「幻化收藏」染料和绝武放到鸟包\n也可以使用雇员名字。支持名称包含、HQ / NQ 和满后补位。");
        Flow("一键分析");
        bool pending=adviceTask is {IsCompleted:false};
        ImGui.BeginDisabled(pending);
        bool analyze=Primary(pending?"分析中…":"一键分析");
        ImGui.EndDisabled();
        if(analyze && !pending)
        {
            RunShelfAnalysis(online || !string.IsNullOrWhiteSpace(adviceText));
            onlineAdvice=online;return true;
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip(online?"发送要求与匿名分类统计。只生成草案，勾选后应用。":"仅本机计算，不访问网络。");
        Flow("AI 设置");
        if(Button("AI 设置")){Navigate(SettingsPage);preferenceTab=6;return true;}
        return false;
    }
    private void DrawAdvisor(ShelfProposal draft)
    {
        if(adviceRequested)
        {
            adviceRequested=false;shelfRequested=false;proposalSource=plan;
            var context=new AdviceContext(settings,PreviewScope(),draft,adviceText,LookupKeys().ToArray());
            advice=context;
            if(!context.Targets.Any())adviceMessage="请先勾选可用的雇员或鸟包。";
            else if(onlineAdvice)
            {
                adviceCancel=new();
                var known=LookupKeys().Select(key=>new Store(key,Label(key),[],default));
                adviceTask=new AdvisorClient(advisorHttp).Ask(config.Advisor,context.Payload(known),adviceCancel.Token);
            }
            else {context.Local();adviceMessage="已按本地指令生成草案。";}
            ImGui.SetScrollY(0);
        }
        if(advice is not {} current)return;
        if(AdviceBar())return;
        if(!ReferenceEquals(proposalSource,plan))
        {
            CancelAdvisor(ref adviceCancel);adviceTask=null;advicePreview=null;
            ImGui.TextColored(Amber,"库存或规则已有变化，请重新分析。");
            return;
        }
        if(adviceTask is {} task)
        {
            if(!task.IsCompleted)
            {
                Hint("正在等待 AI 建议，尚未更改规则…");
                Same();if(Button("取消请求")){DiscardAdvice();shelfRequested=true;}
                return;
            }
            adviceTask=null;CancelAdvisor(ref adviceCancel);
            adviceMessage=current.Review(task.Result);
        }
        if(previousAdvice!=null){current.KeepEdits(previousAdvice);previousAdvice=null;}
        if(current.Prompt!=adviceText.Trim())
        {
            ImGui.TextColored(Amber,"要求已修改，请点击一键分析更新建议。");
            advicePreview=null;return;
        }
        ImGui.Separator();
        ImGui.TextWrapped(adviceMessage);
        if(current.Automatic && current.Choices.Count==0)Hint("暂无可用建议，可以返回本地分配草案。");
        if(!current.Automatic && current.Choices.Count==0)Hint("没有可应用的调整。可修改要求，或检查参与仓库和手动规则。");
        if(draft.ManualCount>0)ImGui.TextColored(Gold,$"保留本次手动调整 {draft.ManualCount} 项，将同时保存。");
        foreach(string skip in current.Skipped)
        {ImGui.PushStyleColor(ImGuiCol.Text,Amber);ImGui.TextWrapped("已跳过  "+skip);ImGui.PopStyleColor();}
        if(current.Choices.Count==0)return;
        int count=current.Choices.Count(x=>x.Selected);
        ImGui.AlignTextToFramePadding();ImGui.TextColored(Aqua,$"采纳 {count} / {current.Choices.Count} 项");
        Same();if(ImGui.SmallButton("全选")){foreach(var c in current.Choices)c.Selected=true;advicePreview=null;}
        Same();if(ImGui.SmallButton("全不选")){foreach(var c in current.Choices)c.Selected=false;advicePreview=null;}
        ImGui.TextWrapped("只调整未手动指定的物品。新组优先于自动预设，已有自定义组和单品规则优先保留。");
        if(quickMode)ImGui.TextDisabled("按全面整理试算。背包整理不会重排其他仓库。");
        var trial=advicePreview??=current.Calculate((scope,o)=>CrossPlan(scope,proposal:o),Info);
        foreach(var s in trial.Report.Shelves)
        {
            string line=$"{SpaceLabel(s.Key)}   {s.Before} → {s.After} / {s.Capacity}";
            Flow(line);ImGui.TextColored(s.After>=s.Capacity?Amber:Gold,line);
        }
        if(!trial.Report.Forecast)
            ImGui.TextWrapped(trial.Report.Source.Warnings.FirstOrDefault(w=>w.StartsWith("预览未应用"))??"当前方案不可执行，请调整勾选。");
        ImGui.Separator();
        if(ImGui.BeginTable("##adviceReview",3,ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("采纳",ImGuiTableColumnFlags.WidthFixed,43*Scale);
            ImGui.TableSetupColumn("分类与原因",ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("优先存入",ImGuiTableColumnFlags.WidthFixed,157*Scale);
            ImGui.TableHeadersRow();
            int index=0;
            foreach(var c in current.Choices)
            {
                ImGui.PushID(index++);
                ImGui.TableNextRow();ImGui.TableNextColumn();
                if(ImGui.Checkbox("##choice",ref c.Selected))advicePreview=null;
                ImGui.TableNextColumn();ImGui.TextColored(c.Selected?Gold:Rgb(colors.Muted),c.Title);
                ImGui.TextWrapped(c.Detail);
                if(c.Reason!=""){ImGui.PushStyleColor(ImGuiCol.Text,Rgb(colors.Muted));ImGui.TextWrapped(c.Reason);ImGui.PopStyleColor();}
                if(c.Selected && advicePreview!=null && c.Conflicts.Count>0)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text,Amber);
                    ImGui.TextWrapped(string.Join("，",c.Conflicts.OrderByDescending(p=>p.Value).Select(p=>$"{p.Key} {p.Value} 格")));
                    ImGui.PopStyleColor();
                }
                ImGui.TableNextColumn();ImGui.SetNextItemWidth(-1);
                if(ImGui.BeginCombo("##to",SpaceLabel(c.Target)))
                {
                    foreach(string key in current.Targets)
                    {
                        if(c.Rule?.AfterPreset==true && key=="bag")continue;
                        if(ImGui.Selectable(SpaceLabel(key)+"###to"+key,key==c.Target))
                        {c.Move(key);advicePreview=null;}
                    }
                    ImGui.EndCombo();
                }
                if(c.Selected && advicePreview!=null)
                {
                    ImGui.TextDisabled((c.Edited?"手动 · ":"")+(c.Hits==0?"当前未命中":$"涉及 {c.Hits} 格"));
                    if(c.Protected!=0)ImGui.TextColored(Amber,$"沿用原规则 {c.Protected} 格");
                }
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
    }
    private void AdvisorActions(ShelfProposal draft)
    {
        if(Button("返回本地草案"))
        {
            DiscardAdvice();shelfRequested=true;proposalSource=null;return;
        }
        Same();if(Button("放弃"))
        {
            DiscardAdvice();shelfProposal=null;proposalSource=null;shelfRequested=false;ClearDepotSelection();
            ShelfNotice("已放弃本次草案，原设置未变。");return;
        }
        int selected=advice?.Choices.Count(c=>c.Selected)??0;
        bool valid=selected>0 && advicePreview?.Report.Forecast==true && !dirty && ReferenceEquals(plan,proposalSource)
            && !Running && !sortDialog && native==null && (demo || character!=0 && character==player.ContentId);
        string caption=$"应用所选  {selected}";
        RightButtons(caption);
        ImGui.BeginDisabled(!valid);
        bool apply=Primary(caption);ImGui.EndDisabled();
        if(!apply || !valid || advicePreview is not {} trial)return;
        if(advice==null || !advice.Apply(settings,trial)){proposalSource=null;advicePreview=null;return;}
        DiscardAdvice();shelfProposal=null;proposalSource=null;ClearDepotSelection();ClearSuggestion();Change();
        adviceText="";
        ShelfNotice($"已应用 {selected} 项建议，保留手动规则。尚未移动物品。");
    }
}
