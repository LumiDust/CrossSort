using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using System.Text;
using System.Text.Json;

namespace CrossSort;

public sealed partial class Plugin
{
    private FileDialogManager? presetFiles;
    private PresetReview? presetReview;
    private Options? presetPrevious;
    private bool exportBackpack,importBackpack,undoBag;
    private string presetNotice="",presetTitle="";
    private readonly HashSet<int> reviewExpanded=[];
    private (Plan Source,Options Draft,string Summary)? autoImpact;
    private void ResetPresetPage()
    {
        presetFiles=null;presetReview=null;presetPrevious=null;
        exportBackpack=importBackpack=undoBag=false;
        presetNotice=presetTitle="";
        autoImpact=null;
    }
    private void PresetAction(Action action)
    {
        presetNotice="";
        try{action();}
        catch(Exception e)
        {
            presetNotice=e switch
            {
                JsonException=>"无法识别预设格式，请使用跨仓整理导出的完整 JSON。",
                InvalidDataException=>e.Message,
                _=>"操作未完成，请检查文件或剪贴板。"
            };
            log.Warning(e,"CrossSort 预设操作未完成");
        }
    }
    private void ReviewImport(string text)
    {
        reviewExpanded.Clear();
        presetReview=null;
        var items=data.GetExcelSheet<Lumina.Excel.Sheets.Item>();
        presetReview=SortingPresets.Preview(text,LookupRoster.Keys.ToArray(),
            id=>items.GetRowOrDefault(id) is {} row && !row.Name.IsEmpty);
        importBackpack=false;presetTitle="导入分类与分配";
    }
    private void ReviewLayout(bool reset)
    {
        reviewExpanded.Clear();
        var keys=LookupRoster.Keys.ToArray();
        var next=reset?SortingPresets.Automatic():SortingPresets.Layout(settings,keys.Where(Included).ToArray());
        if(reset)next.Normalize();
        presetReview=new(next,false,[],keys);
        presetTitle=reset?"恢复初始分类与分配":"仅重新分配内置组";
    }
    private void ReviewAutomatic()
    {
        reviewExpanded.Clear();
        preferenceTab=4;Navigate(SettingsPage);
        presetReview=new(SortingPresets.Automatic(settings),false,[],LookupRoster.Keys.ToArray());
        presetTitle="大类改为自动分配";
    }
    private string AutomaticImpact(Options next)
    {
        if(dirty || MissingScope || requiresRead)return "库存未读全，暂时只能对照规则。";
        if(quickMode || !settings.TransitOnly && (deposits.Count>0 || delivered.Count>0))
            return "仅存余量或有单次入库时，仅对照规则。";
        if(autoImpact is {} last && ReferenceEquals(last.Source,plan) && ReferenceEquals(last.Draft,next))
            return last.Summary;
        // Only destinations differ, so existing stack classifications remain valid.
        var simulated=Planner.Build(PreviewScope(),next,Name,Info,
            recipes:!next.TransitOnly && next.Targets.Count!=0?Recipes:null);
        string summary;
        if(!simulated.WarehouseSort)summary=simulated.Warnings.FirstOrDefault()??"无法生成自动分配预览。";
        else if(!plan.WarehouseSort)summary="当前方案不可用，自动分配可生成预览。";
        else
        {
            var after=new Distribution(next,simulated,true);
            int Free(Plan p)=>p.Result["bag"].Count(i=>i==null);
            string pack=next.TransitOnly?"背包仅中转":$"背包空位 {Free(plan)} → {Free(simulated)} 格";
            summary=$"现有方案 → 自动分配    {pack}    分散细类 {BoardData().Split.Length} → {after.Split.Length} 组";
            if(PreviewScope().Any(s=>s.Cached))summary+="    含缓存";
        }
        autoImpact=(plan,next,summary);return summary;
    }
    private void ReviewUpgrade()
    {
        reviewExpanded.Clear();
        presetReview=new(SortingPresets.Upgrade(settings),false,[],LookupRoster.Keys.ToArray());
        presetTitle="升级分级预设";
    }
    private void CommitReview()
    {
        if(presetReview is not {} review || Running || native!=null || sortDialog || production!=null)return;
        if(!review.Roster.SequenceEqual(LookupRoster.Keys))
        {
            presetReview=null;presetNotice="雇员名单有变，请重新预览。";return;
        }
        if(!demo && (character==0 || character!=player.ContentId))
            throw new InvalidDataException("请先登录角色，再应用预设。");
        var before=SortingPresets.Copy(settings);
        bool withBag=review.Bag && importBackpack;
        try
        {
            SortingPresets.Apply(settings,review.Result,withBag);
            Change();
        }
        catch
        {
            SortingPresets.Apply(settings,before,true);
            Change();throw;
        }
        presetPrevious=before;undoBag=withBag;
        CollapseClasses();ResetDepotTree();
        familyView=null;previewRead=null;ResetMergeSelection();
        presetReview=null;presetNotice="已应用并更新预览，未移动物品。";
    }
    private void DrawPresetPage()
    {
        var keys=LookupRoster.Keys.ToArray();
        if(presetReview is not {} review)
        {
            int count=keys.Count(Included);
            if(!InitialGroups.HasTree(settings))
            {
                ImGui.TextColored(Gold,"分级预设");
                ImGui.TextWrapped("把现有内置组整理成大类并补齐细分。保留自定义组、单品指定和仓库设置。");
                if(Primary("升级分级预设…"))PresetAction(ReviewUpgrade);
                ImGui.Separator();
            }
            ImGui.TextColored(Gold,"自动分配");
            ImGui.TextWrapped("新角色默认按库存和空位集中同类。已有角色可以只解除内置大类的仓库指定。");
            if(Button("大类改为自动…"))PresetAction(ReviewAutomatic);
            ImGui.Separator();
            ImGui.TextColored(Gold,"按雇员分工");
            ImGui.TextWrapped(count>0?$"按已选的 {count} 名雇员分配内置分类。保留自定义组、优先级和背包规则。":
                "先读取雇员名单并选择整理范围，即可预览推荐分配。");
            ImGui.BeginDisabled(count==0);
            if(Primary("预览推荐分配"))PresetAction(()=>ReviewLayout(false));
            ImGui.EndDisabled();
            Flow("恢复初始分类…");if(Button("恢复初始分类…"))PresetAction(()=>ReviewLayout(true));
            ImGui.Spacing();ImGui.Separator();ImGui.Spacing();
            ImGui.TextColored(Gold,"导入与导出");
            ImGui.TextWrapped("按完整名单序号对应雇员，不导出角色名和库存。自定义组名与筛选文字原样保留。");
            ImGui.Checkbox("导出时包含背包规则、常用物品和单品首选",ref exportBackpack);
            string Export()=>SortingPresets.Export(settings,keys,exportBackpack);
            if(Button("复制到剪贴板"))PresetAction(()=>{ImGui.SetClipboardText(Export());presetNotice="已复制整理预设。";});
            Flow("导出文件");if(Button("导出文件"))PresetAction(()=>
            {
                var text=Export();
                (presetFiles??=new()).SaveFileDialog("导出整理预设",".json","CrossSort-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),".json",
                    (ok,path)=>{if(ok)PresetAction(()=>
                    {
                        if(!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))path+=".json";
                        if(File.Exists(path))throw new InvalidDataException("该文件已存在，请另选文件名。");
                        using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
                        output.Write(Encoding.UTF8.GetBytes(text));
                        presetNotice="已导出至 "+path;
                    });});
            });
            if(Button("从剪贴板导入"))PresetAction(()=>ReviewImport(ImGui.GetClipboardText()));
            Flow("从文件导入");if(Button("从文件导入"))PresetAction(()=>
                (presetFiles??=new()).OpenFileDialog("导入整理预设",".json",(bool ok,string path)=>
                {
                    if(!ok)return;
                    PresetAction(()=>
                    {
                        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                        if(input.Length>SortingPresets.MaxBytes)throw new InvalidDataException("文件超过 2 MB。");
                        using var reader=new StreamReader(input,Encoding.UTF8);
                        ReviewImport(reader.ReadToEnd());
                    });
                }));
            if(presetPrevious is {} previous)
            {
                Flow("恢复应用前的预设…");
                if(Button("恢复应用前的预设…"))
                {
                    reviewExpanded.Clear();presetReview=new(previous,undoBag,[],keys);
                    importBackpack=undoBag;presetTitle="恢复应用前的预设";presetNotice="";
                }
            }
            presetFiles?.Draw();
        }
        else
        {
            var next=review.Result;
            ImGui.TextColored(Gold,presetTitle+"   ·   确认前不会修改");
            int Roots(Options o)=>o.Priority.Count(i=>o.ParentOf(i)==0);
            ImGui.TextWrapped($"顶层 {Roots(settings)} → {Roots(next)}    子组 {next.Priority.Count-Roots(next)}    自定义 {settings.Priority.Count(x=>x>=1000)} → {next.Priority.Count(x=>x>=1000)}    单品指定 {settings.ItemGroups.Count} → {next.ItemGroups.Count}");
            if(presetTitle=="升级分级预设")ImGui.TextWrapped("大类沿用原先排在最前的内置组仓库，去向不同的子组保留单独设置。装备先按副本、制作与兑换来源匹配，重叠规则的归属可能改变。应用后可撤销。");
            if(presetTitle=="大类改为自动分配")
            {
                ImGui.TextWrapped("清除内置大类的首选仓、备用仓和优先留位。跟随项一起改为自动，已单设的子组、自定义组和单品指定保持不变。");
                ImGui.TextWrapped(AutomaticImpact(next));
                if(next.Strict.Count>0)ImGui.TextColored(Amber,"只收指定组的仓库不接收自动分配，请核对下方去向。");
            }
            if(next.PendingLayout)ImGui.TextWrapped("读取雇员名单后将自动分配大类。");
            if(presetTitle=="恢复初始分类与分配")ImGui.TextColored(Amber,"将移除自定义组、单品指定和排除，并恢复分类顺序。");
            if(presetTitle=="导入分类与分配")ImGui.TextWrapped("替换当前分类与仓库分配，包括同名规则、单品排除和只收指定组。保留本角色参与范围及运行设置。");
            if(review.Missing.Length>0)
                ImGui.TextWrapped("缺少第 "+string.Join("、",review.Missing)+" 名雇员，相关去向按顺序跳过，无剩余目标时自动分配。");
            if(review.Bag)ImGui.Checkbox($"同时替换背包规则和单品首选（保留 {next.Rules.Count}，不放入 {next.NoBag.Count}，单品首选 {next.ItemHomes.Count}）",ref importBackpack);
            else ImGui.TextDisabled("保留当前背包规则、常用物品和单品首选。");
            if(Button("取消")){presetReview=null;presetNotice="";}
            Same();ImGui.BeginDisabled(Running || native!=null || sortDialog || production!=null);
            if(Primary("确认应用"))PresetAction(CommitReview);
            ImGui.EndDisabled();
            string Warehouse(string key)=>Label(key)+(SortsStore(key)?"":"（未参与）");
            string RouteText(Options o,int id)
            {
                var list=o.Destinations(id).Select(Warehouse).ToArray();
                return (o.Classes[id].FollowParent?"跟随上级 · ":"")+(o.Reserves(id)?"优先留位 · ":"")+
                    (list.Length==0?"自动分配":string.Join(" → ",list));
            }
            if(Panel("##presetReview",0,Math.Max(160*Scale,ImGui.GetContentRegionAvail().Y-54*Scale)))
            {
                ImGui.TextWrapped("只收指定组    "+(next.Strict.Count==0?"无":string.Join("、",next.Strict.Select(Warehouse)))+
                    "    优先腾空背包和鸟包 "+(next.KeepSpace?"开":"关"));
                var children=next.Priority.ToLookup(next.ParentOf);
                void Show(int parent,int depth)
                {
                    foreach(int id in children[parent])
                    {
                        ImGui.PushID(id);
                        string dest=RouteText(next,id),old=settings.Classes.ContainsKey(id)?RouteText(settings,id):"新增";
                        if(depth==0)ImGui.Separator();
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX()+depth*16*Scale);
                        bool open=reviewExpanded.Contains(id);
                        if(children.Contains(id))
                        {
                            if(ImGui.ArrowButton("##toggle",open?ImGuiDir.Down:ImGuiDir.Right))
                            {
                                if(open)reviewExpanded.Remove(id);else reviewExpanded.Add(id);
                                open=!open;
                            }
                            Same();
                        }
                        ImGui.TextColored(Gold,next.GroupName(id)+(next.Active(id)?"":"（停用）"));
                        Flow(200*Scale);ImGui.TextWrapped(old==dest?dest:old+"  ⇒  "+dest);
                        if(open)Show(id,depth+1);
                        ImGui.PopID();
                    }
                }
                Show(0,0);
                foreach(int id in settings.Priority.Except(next.Priority).Where(i=>i>=1000 || settings.ParentOf(i)==0))
                    ImGui.TextColored(Amber,"移除   "+settings.GroupName(id));
            }
            EndPanel();
        }
        if(presetNotice!="")ImGui.TextWrapped(presetNotice);
    }
}
