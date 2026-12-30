using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private uint exchangeToken;
    private bool exchangeSeparate,onlyTracked;
    private ExchangePlan? exchangePlan;
    private CollectionIndex? exchangeIndex;
    private ExchangeChoice[]? exchangeChoices;
    private sealed record ExchangeChoice(WeaponEntry Item,ExchangeOffer? Offer,uint[] Tokens,string Search,string Reason);

    private void ResetExchangeView()
    {
        exchangeToken=0;exchangeSeparate=false;
        onlyTracked=settings?.TrackedWeapons?.Count>0;
        exchangePlan=null;exchangeIndex=null;exchangeChoices=null;
        ResetExchangeKitReview();
    }
    private void OpenExchangeToken(uint id)
    {
        Navigate(GalleryPage);
        SelectGalleryTab(ExchangePage);
        exchangeToken=id;onlyTracked=false;
    }
    private void UpdateGoals(IEnumerable<uint> ids,bool add)
    {
        if(!GalleryReady)return;
        if(add)settings.TrackedWeapons.UnionWith(ids);
        else settings.TrackedWeapons.ExceptWith(ids);
        exchangePlan=null;
        if(ids.Any(id=>liveRules.Exchanges.ForReward(id).Count==0))exchangeChoices=null;
        ResetExchangeKitReview();
        SavePreferences();
    }

    private void DrawTrackGroup(WeaponPage result,CollectionIndex index)
    {
        if(!ImGui.BeginPopup("##trackVisible"))return;
        try
        {
            var ids=result.Groups.SelectMany(g=>g.Cards).SelectMany(c=>c.Track.Final).Select(e=>e.Id)
                .Where(id=>!settings.TrackedWeapons.Contains(id) && !CollectionIndex.Matches(index.State(id),galleryHistory))
                .Distinct().ToArray();
            ImGui.TextUnformatted("关注筛选内各职业缺少的最高阶段原件");
            ImGui.TextDisabled("剑盾分别记录，跳过已有记录和已关注项。");
            ImGui.BeginDisabled(!GalleryReady || ids.Length==0);
            if(Primary($"关注 {ids.Length} 件"))
            {
                UpdateGoals(ids,true);
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndDisabled();
        }
        finally{ImGui.EndPopup();}
    }

    private void DrawWeaponGoal(WeaponEntry chosen)
    {
        bool tracked=settings.TrackedWeapons.Contains(chosen.Id);
        ImGui.BeginDisabled(!GalleryReady);
        if(Button(tracked?"取消关注":"关注此阶段"))UpdateGoals([chosen.Id],!tracked);
        ImGui.EndDisabled();
        var offers=liveRules.Exchanges.ForReward(chosen.Id);
        if(offers.Count==0)
        {
            Flow("仅追踪此物品");
            ImGui.TextDisabled("仅追踪此物品");
        }
        foreach(var offer in offers)
        {
            string label=$"{Name(offer.Token)} ×{offer.Cost} · {(offer.Rewards.Length==2?"剑盾同换":"单换")}";
            Flow(label);
            if(Button(label+"##"+offer.ShopId)){OpenExchangeToken(offer.Token);return;}
        }
    }

    private void DrawExchangeView(CollectionIndex index)
    {
        if(index!=exchangeIndex)
        {
            exchangeIndex=index;exchangePlan=null;exchangeChoices=null;
            ResetExchangeKitReview();
        }
        bool wasTracked=onlyTracked,wasHistory=galleryHistory;
        int filter=galleryFilter;
        if(ViewTab("兑换目录",!onlyTracked))onlyTracked=false;
        Flow("我的目标");
        if(ViewTab("我的目标",onlyTracked))onlyTracked=true;
        Flow(193*Scale);
        bool changed=GallerySearchBox(193,"职业、武器、代币或 ID");
        GalleryFilter(["全部","材料已够","只差 1 个","未收齐"]);
        Flow("收过即可");
        if(ViewTab("收过即可",galleryHistory))galleryHistory=true;
        Flow("现在持有");
        if(ViewTab("现在持有",!galleryHistory))galleryHistory=false;
        if(wasTracked!=onlyTracked){exchangeToken=0;galleryFilter=0;gallerySearch="";}
        if(exchangeToken!=0)
        {
            string clear=Name(exchangeToken)+" ×";
            Flow(clear);
            if(Button(clear)){exchangeToken=0;changed=true;}
        }
        if(wasHistory!=galleryHistory)exchangePlan=null;
        if(changed || wasTracked!=onlyTracked || filter!=galleryFilter || wasHistory!=galleryHistory)
        {
            roomPage=0;resetGalleryScroll=true;
            ResetExchangeKitReview();
        }
        var wallet=new ExchangeWallet(stockIndex,settings,supplyTree,requiresRead || !GalleryReady,MissingLive);
        var panes=Panes(375,1150,340,0.56f);
        bool left=Panel("##exchangeChoices",panes.Width,panes.Height);
        try{if(left && DrawExchangeChoices(index,wallet))return;}
        finally{EndPanel();}
        if(!panes.Stacked)Same();
        bool right=Panel("##exchangeTotals",0,panes.Detail);
        try{if(right)DrawExchangeTotals(index,wallet);}
        finally{EndPanel();}
    }

    private ExchangeChoice[] ExchangeChoices(CollectionIndex index)
    {
        var entries=new List<ExchangeChoice>();
        foreach(var w in galleryWeapons)
        {
            var offers=liveRules.Exchanges.ForReward(w.Id);
            if(offers.Count==0 && !settings.TrackedWeapons.Contains(w.Id))continue;
            var (best,reason)=ExchangePlan.Quote(w.Id,liveRules.Exchanges.ForReward,index.State);
            uint[] tokens=offers.Select(o=>o.Token).Distinct().ToArray();
            entries.Add(new(w,best,tokens,$"{w.Series} {w.Job} {w.Stage} {Name(w.Id)} {string.Join(" ",tokens.Select(Name))}",reason));
        }
        return entries.OrderBy(x=>x.Item.Series).ThenBy(x=>x.Item.Job).ThenByDescending(x=>x.Item.Rank).ToArray();
    }

    private bool DrawExchangeChoices(CollectionIndex index,ExchangeWallet wallet)
    {
        const int size=32;
        string term=gallerySearch.Trim();
        bool numeric=uint.TryParse(term,out uint exact);
        bool Match(ExchangeChoice choice)
        {
            uint id=choice.Item.Id;
            if(onlyTracked?!settings.TrackedWeapons.Contains(id):choice.Tokens.Length==0)return false;
            if(exchangeToken!=0 && !choice.Tokens.Contains(exchangeToken))return false;
            if(term!="" && (numeric?id!=exact && !choice.Tokens.Contains(exact):!GalleryMatch(choice.Search,term)))return false;
            if(galleryFilter==0)return true;
            if(CollectionIndex.Matches(index.State(id),galleryHistory))return false;
            if(galleryFilter==3)return true;
            if(choice.Offer is not {} offer)return false;
            var b=wallet.Read(offer.Token,offer.Cost);
            return b.Allowed && !sessionLocks.Contains(b.Token) &&
                (galleryFilter==1?b.Gap==0:b.Gap==1 && !b.Incomplete);
        }
        var list=(exchangeChoices??=ExchangeChoices(index)).Where(Match).ToArray();
        if(list.Length==0)
        {
            ImGui.TextWrapped(onlyTracked && settings.TrackedWeapons.Count==0?
                "在兑换目录勾选武器，或回到各系列关注具体阶段。":galleryFilter==2 && (requiresRead || MissingLive)?
                "部分库存待核对。刷新后才能判断是否只差 1 个。":"当前条件下没有结果。");
            return false;
        }
        int pages=(list.Length+size-1)/size;
        roomPage=Math.Clamp(roomPage,0,pages-1);
        ImGui.TextDisabled($"{list.Length} 件 · 单件试算 · 点击装备查位置");
        if(pages>1)
        {
            Flow("上一页");
            if(Button("上一页"))roomPage=Math.Max(0,roomPage-1);
            Flow("10 / 10");ImGui.TextUnformatted($"{roomPage+1} / {pages}");
            Flow("下一页");
            if(Button("下一页"))roomPage=Math.Min(pages-1,roomPage+1);
        }
        if(!ImGui.BeginTable("##exchangeRows",2,ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|
            ImGuiTableFlags.BordersInnerH|ImGuiTableFlags.SizingStretchProp))return false;
        try
        {
            if(resetGalleryScroll){ImGui.SetScrollY(0);resetGalleryScroll=false;}
            ImGui.TableSetupColumn("关注 · 装备",ImGuiTableColumnFlags.WidthStretch,0.55f);
            ImGui.TableSetupColumn("代币 · 单件缺口",ImGuiTableColumnFlags.WidthStretch,0.45f);
            ImGui.TableSetupScrollFreeze(0,1);
            ImGui.TableHeadersRow();
            foreach(var choice in list.Skip(roomPage*size).Take(size))
            {
                var w=choice.Item;
                ImGui.PushID((int)w.Id);
                try
                {
                    ImGui.TableNextRow();ImGui.TableNextColumn();
                    bool on=settings.TrackedWeapons.Contains(w.Id);
                    ImGui.BeginDisabled(!GalleryReady);
                    if(ImGui.Checkbox("##watch",ref on))UpdateGoals([w.Id],on);
                    ImGui.EndDisabled();
                    Same();StockIcon(w.Id);
                    if(ImGui.Selectable(Name(w.Id)))
                    {
                        SelectGalleryTab(Array.IndexOf(GalleryTabs,w.Family));
                        gallerySearch=w.Id.ToString();galleryId=w.Id;
                        return true;
                    }
                    if(ImGui.IsItemHovered())ImGui.SetTooltip($"{w.Series} · {Name(w.Id)}  #{w.Id}");
                    ImGui.TextDisabled($"{w.Job} · {(w.Replica?"复制品 · ":"")}{GalleryState(index,w.Id)}");
                    ImGui.TableNextColumn();
                    if(choice.Offer is not {} offer)
                    {
                        ImGui.TextWrapped(choice.Reason);
                        continue;
                    }
                    var b=wallet.Read(offer.Token,offer.Cost);
                    ImGui.TextWrapped($"{Name(b.Token)} ×{b.Spend}"+(offer.Rewards.Length==2?" · 整套":""));
                    string block=sessionLocks.Contains(b.Token)?"本次保护":b.Block;
                    string gap=block!=""?block:b.Gap==0?"已够":b.Incomplete?$"差 {b.Gap} · 待核":$"缺 {b.Gap}";
                    ImGui.TextColored(block=="" && b.Gap==0?Aqua:Gold,$"包 {b.Bag} · 可取 {(block==""?b.Take:0)} · {gap}");
                    if(ImGui.IsItemHovered())ImGui.SetTooltip($"日常保留 {b.Keep} · 缓存 {b.Cached} 不计可取");
                }
                finally{ImGui.PopID();}
            }
        }
        finally{ImGui.EndTable();}
        return false;
    }

    private void DrawExchangeTotals(CollectionIndex index,ExchangeWallet wallet)
    {
        var tracked=settings.TrackedWeapons;
        ImGui.TextColored(Aqua,$"全部关注  {tracked.Count} 件");
        if(tracked.Count==0 && settings.LinkedExchangeKit()==null)
        {
            ImGui.TextWrapped("勾选装备后，在这里合计代币。剑盾同换只算一笔。");
            ImGui.TextDisabled("仅核对材料，兑换资格请在游戏内确认。");
            return;
        }
        ExchangePlan Plan()=>ExchangePlan.Build(tracked,liveRules.Exchanges.ForReward,index.State,
            galleryHistory,exchangeSeparate);
        var plan=exchangePlan??=Plan();
        if(plan.CanSplit && ImGui.Checkbox("可单换的剑盾分开计算",ref exchangeSeparate))
        {
            ResetExchangeKitReview();
            plan=exchangePlan=Plan();
        }
        ImGui.TextWrapped($"合计 {plan.Orders.Count} 笔 · 跳过 {plan.Skipped.Count} 件。左侧筛选不改变合计。");
        var targets=new Dictionary<uint,int>();
        foreach(var (token,spend) in plan.Costs)
        {
            var b=wallet.Read(token,spend);
            string block=sessionLocks.Contains(token)?"本次保护":b.Block;
            if(block=="")targets[token]=b.Target;
            ImGui.Separator();
            StockIcon(token);
            if(Button(Name(token)+"##token"+token))
            {
                exchangeToken=token;onlyTracked=false;roomPage=galleryFilter=0;gallerySearch="";resetGalleryScroll=true;
                ResetExchangeKitReview();
            }
            Flow("查库存");
            if(Button("查库存##token"+token)){Navigate(6);LookUp(token);return;}
            ImGui.TextWrapped($"兑换需 {spend} · 保留 {b.Keep} · 背包目标 {b.Target}");
            ImGui.TextWrapped($"背包 {b.Bag} · 可取 {(block==""?b.Take:0)} · "+
                (block!=""?$"{block}，不写入清单":b.Gap==0?"材料已够":$"还差 {b.Gap}"));
            var places=stockIndex.Find(token).Where(x=>x.Store.Key!="bag").GroupBy(x=>x.Store)
                .Select(g=>$"{g.Key.Name} ×{g.Sum(x=>x.Item.Count)}"+
                    (!g.First().Included?"（未参与）":g.Key.Cached || requiresRead?"（缓存）":g.Any(x=>x.Item.Locked)?"（含锁定）":""));
            if(string.Join("、",places) is {Length:>0} sources)ImGui.TextWrapped(sources);
            if(b.Incomplete)ImGui.TextColored(Gold,$"部分库存待核对 · 缓存 {b.Cached} 未计入");
        }
        ImGui.Separator();
        if(requiresRead || !GalleryReady)
        {
            ResetExchangeKitReview();
            ImGui.TextWrapped("库存待刷新，请实读后再核对清单。");
        }
        else if(DrawExchangeKit(targets,wallet))return;
        ImGui.TextDisabled("仅计算材料，不校验兑换资格，不自动兑换。");
        if(plan.Orders.Count>0 && ImGui.CollapsingHeader($"兑换明细  {plan.Orders.Count} 笔"))
            foreach(var offer in plan.Orders)
                ImGui.TextWrapped($"{Name(offer.Token)} ×{offer.Cost} → {string.Join(" ＋ ",offer.Rewards.Select(Name))}");
        if(plan.Skipped.Count>0 && ImGui.CollapsingHeader($"未计入  {plan.Skipped.Count} 件"))
            foreach(var (id,reason) in plan.Skipped)
            {
                ImGui.TextWrapped($"{Name(id)} · {reason}");
                if(!galleryWeapons.Any(w=>w.Id==id) && Button("取消关注##missing"+id))UpdateGoals([id],false);
            }
    }
}
