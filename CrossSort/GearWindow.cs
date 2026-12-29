using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;
using UIState=FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;

namespace CrossSort;

public sealed partial class Plugin
{
    private GearIndex? gearIndex;
    private string gearError="",gearSearch="";
    private uint gearSelected;
    private bool hideStored=true,showUnmatched;
    private sealed record GearRow(GearAdvice Advice,string Locations,int Count)
    {
        internal CabinetCounts Cabinet {get;set;}
    }

    private void CabinetLabel(CabinetCounts c,string prefix="")
    {
        string label=c.Complete?"已收录":c.Stored>0?$"部分收录 {c.Stored}/{c.Total}":
            c.Missing>0?"未收录":"待核对";
        if(c.Total>1 && c.Stored==0)label+=$" {(c.Missing>0?c.Missing:c.Unknown)} 种";
        if(c.Unknown>0 && c.Unknown<c.Total)label+=$" · 待核对 {c.Unknown}";
        ImGui.TextColored(c.Complete?Aqua:c.Stored>0?Gold:c.Missing>0?Amber:Rgb(colors.Muted),prefix+label);
    }
    private GearRow[] gearRows=[];
    private Plan? gearSnapshot;

    private void RefreshGear(List<Store> scope)
    {
        if(ReferenceEquals(gearSnapshot,plan))return;
        gearSnapshot=plan;gearError="";gearRows=[];
        try
        {
            if(gearIndex==null)
            {
                var items=data.GetExcelSheet<Item>();
                gearIndex=new(data.GetExcelSheet<CraftLeve>(),data.GetExcelSheet<Cabinet>(),id=>items.GetRowOrDefault(id));
            }
            gearRows=scope.SelectMany(s=>s.Slots.OfType<Stack>().Where(i=>GearIndex.Candidate(Info(i.Id)))
                    .Select(i=>(store:s.Key,item:i)))
                .GroupBy(x=>x.item.Id).Select(g=>{
                    var locations=g.GroupBy(x=>x.store).Select(w=>{
                        int hq=w.Where(x=>x.item.Hq).Sum(x=>x.item.Count);
                        int nq=w.Where(x=>!x.item.Hq).Sum(x=>x.item.Count);
                        return SpaceLabel(w.Key)+(nq>0?$" ×{nq}":"")+(hq>0?$" HQ ×{hq}":"");
                    });
                    return new GearRow(gearIndex.Get(g.Key),string.Join("、",locations),g.Sum(x=>x.item.Count));
                }).OrderByDescending(r=>r.Advice.Uses.Length>0).ThenByDescending(r=>r.Advice.Box)
                .ThenBy(r=>r.Advice.Id).ToArray();
        }
        catch(Exception ex)
        {
            log.Error(ex,"CrossSort 无法读取理符和收藏柜资料");
            gearError="装备资料读取失败。请检查游戏版本并刷新库存。";
        }
    }

    private static void WikiButton(string title,string url)
    {
        if(ImGui.SmallButton(title))Dalamud.Utility.Util.OpenLink(url);
    }

    private void GearActions()
    {
        if(section==CabinetPage && repairReview is {} plan){Hint(plan.StoreAfter?"修理并收纳 · 仅处理下列背包装备":"仅修理 · 只修待修清单中的背包装备");return;}
        bool batch=section is LevePage or CabinetPage;
        bool leve=section==LevePage;
        int count=leve?leveChoices.Count:cabinetChoices.Values.Sum(v=>Math.Max(1,v.Count));
        ImGui.AlignTextToFramePadding();
        if(batch)
        {
            ImGui.TextColored(Gold,$"已选 {count} 项");
            Same();
            ImGui.TextDisabled(leve?"每箱选一个理符，未指定则自动推荐":"按来源取件，到柜复核后收纳");
        }
        else ImGui.TextDisabled("选择装备查看用途，右侧可直接前往对应清单");
        string task=leve?"规划理符":"规划收纳";
        if(batch)RightButtons("刷新库存",task);
        else RightButtons("刷新库存");
        if(Button("刷新库存")){StartTour();return;}
        if(!batch)return;
        Same();ImGui.BeginDisabled(count==0 || dirty || gearError!="" || error!="" || !stores.ContainsKey("bag"));
        if(Primary(task))
        {
            if(leve)ReviewLeves(PreviewScope());else ReviewCabinet(PreviewScope());
        }
        ImGui.EndDisabled();
    }

    private void DrawGearReport(List<Store> scope)
    {
        RefreshGear(scope);
        if(gearError!=""){ImGui.TextColored(Amber,gearError);return;}
        if(section==CabinetPage && repairReview is {} repairs){DrawRepairReview(repairs);return;}
        if(cabinetReview is {} review){DrawCabinetReview(review,scope);return;}
        if(levePreview is {} batch){DrawLeveReview(batch,scope);return;}
        if(gearPending is {} pick){DrawGearConfirm(pick,scope);return;}
        bool leve=section==LevePage,cabinet=section==CabinetPage;
        if(!leve)
            foreach(var row in gearRows)row.Cabinet=CabinetCounts.Read(row.Advice,KnownCabinet);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold,leve?"制作理符":cabinet?"收藏柜":"装备用途");
        Same();
        if(cabinet && !demo)
        {
            ImGui.TextDisabled(CabinetSummary());Flow("查看收录");
            if(Button("查看收录")){OpenGalleryStore(true);return;}
        }
        else if(leve && !demo)LeveToolbar();
        else
        {
            ImGui.TextDisabled($"已读 {gearRows.Length} 种装备与箱子    可交理符 {gearRows.Count(r=>r.Advice.Deliverable>0)}");
            if(!leve)
            {
                int done=0,partial=0,missing=0,unknown=0;
                foreach(var row in gearRows)
                {
                    var c=row.Cabinet;
                    if(c.Complete)done++;
                    else if(c.Stored>0)partial++;
                    else if(c.Missing>0)missing++;
                    else if(c.Unknown>0)unknown++;
                }
                Flow("已收录 999");ImGui.TextColored(Aqua,$"已收录 {done}");
                if(partial>0){Flow("部分收录 999");ImGui.TextColored(Gold,$"部分收录 {partial}");}
                Flow("未收录 999");ImGui.TextColored(Amber,$"未收录 {missing}");
                if(unknown>0){Flow("待核对 999");ImGui.TextDisabled($"待核对 {unknown}");}
            }
        }
        ImGui.Separator();
        if(cabinet && !demo)DrawCabinetRepairs();
        if(MissingScope || requiresRead)ImGui.TextColored(Amber,"范围内还有未读库存，当前只列出已知物品。");
        string problem=leve?leveProblem:cabinet?cabinetProblem:"";
        if(problem!="")ImGui.TextWrapped(problem);

        var panes=Panes(304,525,461,0.39f);
        GearRow? current=null;
        if(ImGui.BeginChild("##gearItems",new Vector2(panes.Width,panes.Height),true))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##gearSearch",leve?"搜索箱子、职业或理符名":"搜索装备、箱子或物品 ID",ref gearSearch,80);
            var rows=gearRows.Where(row=>{
                var a=row.Advice;
                return (leve?a.Deliverable>0:cabinet?a.Storable>0:showUnmatched || a.Uses.Length>0) &&
                    (gearSearch=="" || Name(a.Id).Contains(gearSearch,StringComparison.OrdinalIgnoreCase) ||
                    a.Id.ToString().Contains(gearSearch) || a.Matches(gearSearch));
            }).ToArray();
            int excluded=0;
            if(cabinet && !demo)
            {
                var pending=rows.Where(r=>CabinetEligible(r.Advice)).ToArray();
                excluded=rows.Length-pending.Length;
                ImGui.Checkbox($"隐藏已收录 {excluded}###hideStored",ref hideStored);
                if(hideStored)rows=pending;
                CabinetToolbar(pending);
            }
            else if(leve && !demo)
            {
                ImGui.AlignTextToFramePadding();Text($"可选 {rows.Count(r=>CanPickBox(r.Advice))} 项");
                Same();if(ImGui.SmallButton("全选结果"))
                    foreach(var row in rows.Where(r=>CanPickBox(r.Advice)))leveChoices.TryAdd(row.Advice.Id,0);
                Same();if(ImGui.SmallButton("清空")){leveChoices.Clear();leveProblem="";}
            }
            else if(!leve && !cabinet)
            {
                ImGui.Checkbox("含暂无建议的物品",ref showUnmatched);
                Same();ImGui.TextDisabled($"{rows.Length} 项");
            }
            ImGui.Separator();
            current=rows.FirstOrDefault(r=>r.Advice.Id==gearSelected)??rows.FirstOrDefault();
            if(current==null)ImGui.TextWrapped(excluded>0?"均已收录或含已收录部件，无需前往旅馆。":"没有符合条件的物品。");
            if(ImGui.BeginChild("##gearRows",Vector2.Zero,false))
            {
                foreach(var row in rows)
                {
                    var a=row.Advice;
                    ImGui.PushID((int)a.Id);
                    bool blocked=cabinet && !demo && !hideStored && !CabinetEligible(a);
                    if(cabinet && !demo)
                    {
                        ImGui.BeginDisabled(blocked);CabinetCheckbox(a);ImGui.EndDisabled();
                    }
                    else if(leve)LeveCheckbox(a);
                    StockIcon(a.Id,"gear");
                    float indent=ImGui.GetCursorPosX();
                    bool active=current==row;
                    if(ImGui.Selectable(Name(a.Id)+"###item",active,ImGuiSelectableFlags.DontClosePopups))
                    {gearSelected=a.Id;current=row;}
                    if(ImGui.IsItemHovered())ImGui.SetTooltip(Name(a.Id)+"\n"+row.Locations+"\n右键加入自定义分组");
                    ItemGroupPopup(a.Id,"gear");
                    if(active && gearPageFocus)ImGui.SetScrollHereY(0.28f);
                    ImGui.SetCursorPosX(indent);
                    if(a.Uses.Length==0)ImGui.TextDisabled(a.Box && a.Known==0?"箱内清单待核对":"暂无建议");
                    else if(cabinet && !blocked && a.ByJob && cabinetChoices.TryGetValue(a.Id,out var chosen))
                    {
                        CabinetLabel(row.Cabinet,"职业箱 · ");
                        ImGui.SetCursorPosX(indent);
                        Hint(chosen.Count==0?"待选择开箱职业":$"已选 {chosen.Count} 个 · "+string.Join("、",a.Uses.Where(u=>chosen.Contains(u.Id)).Select(u=>u.OpeningJob)));
                    }
                    else
                    {
                        if(!cabinet && a.Deliverable>0)Hint($"理符 {a.Deliverable} 种");
                        if(!leve && row.Cabinet.Total>0)
                        {
                            if(!cabinet && a.Deliverable>0)Same();
                            CabinetLabel(row.Cabinet,!cabinet?"收藏柜 · ":a.ByJob?"职业箱 · ":"");
                            if(blocked && !row.Cabinet.Complete){Same();ImGui.TextDisabled("跳过整箱");}
                        }
                    }
                    ImGui.PopID();
                }
                gearPageFocus=false;
            }
            ImGui.EndChild();
        }
        ImGui.EndChild();if(!panes.Stacked)Same();
        if(ImGui.BeginChild("##gearDetail"+current?.Advice.Id,new Vector2(0,panes.Detail),true))
        {
            if(current!=null)GearDetail(current);
            else ImGui.TextDisabled("选择左侧物品查看详情");
        }
        ImGui.EndChild();
    }

    private bool gearPageFocus;
    private unsafe bool? InCabinet(CabinetEntry entry)
    {
        if(demo || !client.IsLoggedIn || character==0 || player.ContentId!=character)return null;
        var ui=UIState.Instance();
        if(ui==null || !ui->Cabinet.IsCabinetLoaded() || ui->Cabinet.UnlockedItems.Count==0)return null;
        return ui->Cabinet.IsItemInCabinet(entry.Row);
    }

    private void GearProtection(uint id)
    {
        Same();
        bool locked=settings.ProtectedGear.Contains(id);
        if(ImGui.Checkbox("保护##gear"+id,ref locked))
        {
            if(locked)settings.ProtectedGear.Add(id);
            else settings.ProtectedGear.Remove(id);
            galleryMatches=null;roomMatches=null;refreshDresserBlocks=0;
            inspectedGear=null;SavePreferences();
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("按角色保存，阻止兵装库整理、自动开箱、交理符或收纳时移动此物品。");
    }

    private void GearDetail(GearRow row)
    {
        var a=row.Advice;
        bool overview=section==GearPage,cabinet=section==CabinetPage;
        StockIcon(a.Id,"gearDetail");ImGui.TextColored(Gold,Name(a.Id));
        ItemGroupPopup(a.Id,"gearDetail");
        GearProtection(a.Id);
        ImGui.TextWrapped(row.Locations);
        if(a.Box && a.Known==0)ImGui.TextWrapped("箱内清单待核对，建议先保留箱子。");
        else if(a.Uses.Length==0)ImGui.TextDisabled("没有匹配的理符或收藏柜用途。");
        else if(a.Box)ImGui.TextDisabled(a.ByJob?"职业箱 · 一次只获得对应职业的产物":$"整套开箱 · 共 {a.Known} 种产物");
        if(overview)
        {
            if(a.Box && a.Description!="")ImGui.TextWrapped(a.Description);
            if(a.Deliverable>0 && Button($"查看制作理符  {a.Deliverable}")){Navigate(LevePage,a.Id);return;}
            if(a.Storable>0)
            {
                if(a.Deliverable>0)Same();
                if(Button($"查看收藏柜  {a.Storable}")){Navigate(CabinetPage,a.Id);if(!CabinetEligible(a))hideStored=false;return;}
            }
        }
        int copyCount=cabinet && !demo && a.ByJob?CabinetCopies.Available(a,PreviewScope()).Length:0;
        if(cabinet && !demo && a.ByJob && a.Storable>0)
        {
            int picks=cabinetChoices.GetValueOrDefault(a.Id)?.Count??0;
            ImGui.TextColored(Aqua,$"已选 {picks} / {copyCount} 个箱子");
            ImGui.TextWrapped("勾选下方职业，每个职业消耗一个箱子。右键装备名可单独开箱。");
        }
        if(cabinet && !a.ByJob && a.Storable>0)
        {
            if(!CabinetEligible(a))
                ImGui.TextColored(Amber,a.Box?"已有部件收录，跳过整箱。":"已收录，无需重复收纳。");
            else if(Button(a.Box?$"单独开箱并收纳 {a.Storable} 件…":"单件收纳…"))
                gearPending=new(a,a.Uses.First(x=>x.Cabinet!=null),null);
        }
        if(cabinet && !a.ByJob)ImGui.TextWrapped("耐久不足会列入待修清单。套装登记、染色、投影和镶嵌装备受保护。");
        if(a.Box || overview)
        {
            WikiButton(a.Box?"箱子 Wiki":"物品 Wiki",GearIndex.Wiki(Name(a.Id)));
            Same();ImGui.TextDisabled("右键产物可查 Wiki");
        }
        foreach(var use in a.Uses)
        {
            if(cabinet && use.Cabinet==null || section==LevePage && use.Leves.Count==0)continue;
            ImGui.Separator();ImGui.PushID((int)use.Id);
            if(a.Box)
            {
                StockIcon(use.Id,"gearOutput");ImGui.TextColored(Gold,use.Name);
                if(ImGui.BeginPopupContextItem("##outputWiki"))
                {
                    ItemGroupMenu([use.Id]);
                    if(cabinet && !demo && a.ByJob && use.OpeningJob!=null && ImGui.MenuItem("单独开箱并收纳…","",false,PickBlock(a,use)==""))gearPending=new(a,use,null);
                    if(ImGui.MenuItem("查看装备 Wiki"))Dalamud.Utility.Util.OpenLink(GearIndex.Wiki(use.Name));
                    ImGui.EndPopup();
                }
                GearProtection(use.Id);
                if(a.ByJob && (!cabinet || demo || use.OpeningJob==null || KnownCabinet(use)==true))ImGui.TextDisabled(use.OpeningJob is {} job?"开箱职业    "+job:"适用职业    "+use.Job);
            }
            if(!cabinet && !overview && !a.Box)WikiButton("物品 Wiki",GearIndex.Wiki(use.Name));
            if((cabinet || overview) && use.Cabinet is {} cr)
            {
                var status=KnownCabinet(use);
                ImGui.TextColored(status==true?Aqua:status==false?Amber:Rgb(colors.Muted),status switch
                    {true=>"已收录",false=>"未收录",_=>"待核对"});
                if(cr.Category!=""){Same();ImGui.TextDisabled(cr.Category);}
                if(cabinet && !demo && status!=true && a.ByJob && use.OpeningJob!=null)
                {
                    string reason=PickBlock(a,use);
                    var targets=cabinetChoices.GetValueOrDefault(a.Id)??[];
                    bool chosen=targets.Contains(use.Id);
                    if(!chosen && targets.Count>=copyCount && reason=="")reason="可用箱子不足";
                    Flow(136*Scale);
                    ImGui.BeginDisabled(!chosen && reason!="");
                    if(ImGui.Checkbox(use.OpeningJob+"##choose",ref chosen))
                    {
                        if(chosen)targets.Add(use.Id);else targets.Remove(use.Id);
                        if(targets.Count==0)cabinetChoices.Remove(a.Id);
                        else cabinetChoices[a.Id]=targets;
                        ClearBoxSources(a.Id);
                    }
                    ImGui.EndDisabled();
                    if(reason!=""){Flow(reason);ImGui.TextColored(Amber,reason);}
                }
            }
            if(overview && use.Leves.Count>0)
                ImGui.TextWrapped("制作理符    "+string.Join("、",use.Leves.Select(t=>t.Name)));
            if(!overview && !cabinet)foreach(var task in use.Leves)
            {
                Hint($"交纳职业    {task.Crafter} {task.Level} 级    受理地 {task.Issuer}");
                ImGui.TextWrapped($"{task.Name}    每次交 {task.Amount} 件"+(task.Rounds>1?$"    最多 {task.Rounds} 次":"")+
                    (task.Cost>1?$"    消耗 {task.Cost} 限额":""));
                ImGui.PushID((int)task.Id);
                if(task.Amount==1 && task.Rounds==1)
                {
                    if(!demo && a.Box && BatchEligible(task))
                    {
                        PickTask(a,task);
                        if(Accepted(task.Id)){Same();if(Button("逐步确认…"))gearPending=new(a,use,task);}
                    }
                    else
                    {
                        if(Button(a.Box?"开箱并交理符…":"交理符…"))gearPending=new(a,use,task);
                        if(!demo){Same();ImGui.TextDisabled(Accepted(task.Id)?"已接取":"需先接取");}
                    }
                }
                else ImGui.TextDisabled("多件或多轮理符仅提供建议。");
                ImGui.PopID();
                if(!a.Box && row.Count<task.Amount)ImGui.TextColored(Amber,$"已读范围还差 {task.Amount-row.Count} 件");
            }
            ImGui.PopID();
        }
    }
}
