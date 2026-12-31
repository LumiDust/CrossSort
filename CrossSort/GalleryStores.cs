using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record RoomMatches(CollectionIndex Index,bool Cabinet,string Query,int Filter,uint[] Ids);
    private RoomMatches? roomMatches;
    private static string GalleryState(CollectionIndex index,uint id)=>index.State(id) switch
    {
        ExhibitState.Located=>"已定位",ExhibitState.Cached=>"有缓存",ExhibitState.History=>"仅历史",_=>"未记录"
    };

    private void DrawGalleryStore(CollectionIndex index,bool cabinet)
    {
        const int pageSize=40;
        if(!demo)ImGui.TextColored(Gold,cabinet?CabinetSummary():DresserStatus);
        if(cabinet)
        {
            Flow("前往收纳");
            if(Button("前往收纳")){Navigate(CabinetPage);return;}
        }
        else if(index.Dresser is {} d)
        {
            int free=DresserCache.Capacity-d.UsedSlots;
            Flow("可用 800 格");Hint($"可用 {free} 格");
        }
        ImGui.TextDisabled(cabinet?"手动打开「放入道具」或「取出道具」列表同步。收纳仍需确认。":
            "打开投影台同步。套装按实际收纳的部位展示，只允许转存未染色、未受保护的独立装备。");
        if(!cabinet && transferReview is {} review){DrawDresserReview(review);return;}
        if(!cabinet && dresserNotice!="")
        {
            ImGui.TextWrapped(dresserNotice);
            Flow("收起提示");if(ImGui.SmallButton("收起提示"))dresserNotice="";
        }
        if(!cabinet && galleryFilter!=6 && index.Dresser!=null)
        {
            if(Button("可转收藏柜")){galleryFilter=6;roomPage=0;galleryId=0;resetGalleryScroll=true;}
            Flow(220*Scale);
        }
        GallerySearchBox(220,cabinet?"装备名或 ID":"装备名、套装名或 ID");
        GalleryFilter(cabinet?["全部可收录","已收录","未收录","持有待收纳","多处或多件","状态未知"]:
            ["已存装备","独立装备","套装部件","多处或多件","收藏柜已收录","已保护","可转收藏柜"]);
        if(!cabinet && index.Dresser==null)
        {
            ImGui.Separator();ImGui.TextWrapped("尚未读取投影台。进入旅馆客房，使用投影台并等待装备列表加载完成。");
            return;
        }

        string term=gallerySearch.Trim();
        bool numeric=uint.TryParse(term,out uint exact);
        bool Matches(uint id)
        {
            var rows=index.Find(id);
            if(numeric && id!=exact)return false;
            if(!numeric && term!="" && !GalleryMatch(Name(id),term) &&
                (cabinet || !rows.Any(x=>x.Outfit!=0 && GalleryMatch(Name(x.Outfit),term))))return false;
            bool? stored=cabinetCache?.Contains(id);
            if(cabinet)return galleryFilter switch
            {
                1=>stored==true,2=>stored==false,
                3=>stored==false && rows.Any(x=>x.Source==ExhibitSource.Storage),
                4=>index.Multiple(id),5=>stored==null,_=>true
            };
            return galleryFilter switch
            {
                1=>rows.Any(x=>x.Source==ExhibitSource.Dresser && x.Outfit==0),
                2=>rows.Any(x=>x.Outfit!=0),3=>index.Multiple(id),4=>stored==true,
                5=>settings.ProtectedGear.Contains(id),6=>stored!=true && ArmoireItems.Contains(id),_=>true
            };
        }
        if(roomMatches?.Index!=index || roomMatches.Cabinet!=cabinet || roomMatches.Query!=term || roomMatches.Filter!=galleryFilter)
        {
            var source=cabinet?ArmoireItems:index.Dresser!.Items.Select(x=>x.Id).Distinct();
            roomMatches=new(index,cabinet,term,galleryFilter,source.Where(Matches).ToArray());
        }
        var ids=roomMatches.Ids;
        int pages=Math.Max(1,(ids.Length+pageSize-1)/pageSize);
        roomPage=Math.Clamp(roomPage,0,pages-1);
        Flow(162*Scale);Hint($"{ids.Length} 种    {roomPage+1} / {pages}");
        if(roomPage>0){Flow("上一页");if(Button("上一页")){roomPage--;resetGalleryScroll=true;}}
        if(roomPage+1<pages){Flow("下一页");if(Button("下一页")){roomPage++;resetGalleryScroll=true;}}
        if(!cabinet && galleryFilter is 4 or 6)
        {
            if(galleryFilter==4 && cabinetCache?.ReadAt==null)
            {
                ImGui.TextWrapped("请先打开收藏柜同步收录状态，再核对投影台。");return;
            }
            ImGui.TextDisabled(CabinetSummary());
            if(galleryFilter==6)
            {
                DresserToolbar(index.Dresser!,ids);
                if(transferReview!=null)return;
            }
        }
        if(ids.Length==0)
        {
            ImGui.Separator();
            ImGui.TextDisabled(cabinet && cabinetCache?.ReadAt==null?"未读取收藏柜，不能判断哪些已经收录。":"当前筛选下没有匹配的装备。");
            return;
        }
        bool duplicates=galleryFilter==(cabinet?4:3);
        if(duplicates || !cabinet && galleryFilter==6)DrawSpaceSummary(index,ids);
        var pageIds=ids.Skip(roomPage*pageSize).Take(pageSize).ToArray();
        if(!pageIds.Contains(galleryId))galleryId=pageIds[0];
        var panes=Panes(295,670,338,0.49f);
        if(Panel("##roomItems",panes.Width,panes.Height))
        {
            if(resetGalleryScroll){ImGui.SetScrollY(0);resetGalleryScroll=false;}
            foreach(uint id in pageIds)
            {
                var rows=index.Find(id);
                string state=GalleryState(index,id);
                if(cabinet)
                {
                    state=cabinetCache?.Contains(id) switch{true=>"已收录",false=>"未收录",_=>"待核对"};
                    if(rows.Any(x=>x.Source==ExhibitSource.Dresser))state+=" · 投影台";
                }
                else
                {
                    bool single=rows.Any(x=>x.Source==ExhibitSource.Dresser && x.Outfit==0);
                    bool outfit=rows.Any(x=>x.Outfit!=0);
                    state=single && outfit?"独立及套装":outfit?"套装部件":"独立装备";
                }
                if(duplicates && spaceCandidates.Contains(id))state="多件 · 预计腾 1 格";
                else if(index.Multiple(id))state+=rows.Any(x=>x.Cached)?" · 疑似重复":" · 多件";
                bool highlight=cabinet?cabinetCache?.Contains(id)==true:index.Multiple(id);
                if(!cabinet && galleryFilter==6)
                {
                    string why=DresserCheckbox(id,index.Dresser!);
                    highlight=why=="" && spaceCandidates.Contains(id);
                    state=why==""?(highlight?"预计腾 1 格":"待核对"):
                        FitDepotLabel(why,Math.Max(88*Scale,ImGui.GetContentRegionAvail().X*0.43f));
                }
                ExhibitRow(id,"",state,highlight);
            }
        }
        EndPanel();if(!panes.Stacked)Same();
        if(Panel("##roomDetail",0,panes.Detail))DrawExhibit(index,galleryId);
        EndPanel();
    }

    private void ExhibitRow(uint id,string prefix,string status,bool highlight,bool collapsible=false)
    {
        ImGui.PushID((int)id);
        StockIcon(id,"exhibitRow");
        float width=ImGui.GetContentRegionAvail().X;
        float right=ImGui.GetCursorScreenPos().X+width;
        float badge=ImGui.CalcTextSize(status).X;
        string title=(prefix==""?"":prefix+"  ")+Name(id);
        var start=ImGui.GetCursorScreenPos();
        if(ImGui.Selectable(FitDepotLabel(title,width-badge-13*Scale)+"###entry",galleryId==id,
            ImGuiSelectableFlags.None,new Vector2(0,ImGui.GetFrameHeight())))galleryId=collapsible && galleryId==id?0:id;
        if(ImGui.IsItemHovered())ImGui.SetTooltip($"{title}   #{id}\n右键加入自定义分组");
        ItemGroupPopup(id,"gallery");
        ImGui.GetWindowDrawList().AddText(new(right-badge-3*Scale,start.Y),ImGui.GetColorU32(highlight?Aqua:Rgb(colors.Muted)),status);
        ImGui.PopID();
    }

    private void DrawExhibit(CollectionIndex index,uint id)
    {
        StockIcon(id,"exhibitDetail");
        ImGui.TextColored(Gold,FitDepotLabel(Name(id),ImGui.GetContentRegionAvail().X-80*Scale));
        if(ImGui.IsItemHovered())ImGui.SetTooltip(Name(id));
        ItemGroupPopup(id,"exhibitDetail");
        GearProtection(id);
        ImGui.TextDisabled($"#{id}    装等 {Info(id).ItemLevel}    {GalleryState(index,id)}");
        ImGui.Separator();
        var rows=index.Find(id);
        if(rows.Count==0)
            ImGui.TextWrapped(index.State(id)==ExhibitState.History?"曾在库存中读到，最近的记录中未定位。":"已读库存未找到该装备。未读仓库和历史任务进度无法推断。");
        else
        {
            if(DrawExhibitSpace(index,id,rows))return;
            DrawCollectionPlaces(id,rows,false);
            if(section!=GalleryPage)return;
        }
        if(ArmoireItems.Contains(id))
        {
            ImGui.TextDisabled(cabinetCache?.Contains(id) switch
            {
                true=>cabinetReady || FreshCabinetRead?"收藏柜已收录":"收藏柜缓存显示已收录",
                false=>"收藏柜目录内 · 上次读取时未收录",_=>"收藏柜目录内 · 收录状态待核对"
            });
            if(cabinetCache?.Contains(id)!=true && rows.Any(x=>x.Storage?.Included==true))
            {
                if(Button("查看收纳条件")){Navigate(CabinetPage,id);return;}
            }
        }
        if(!demo && !settings.ProtectedGear.Contains(id) && HasPickupSource(id))
        {
            if(Primary("从雇员或鸟包取货…")){OpenQuickPickup(id,null);return;}
        }
        if(Button("查找库存与配方")){LookUp(id);return;}
        Flow("加入分组…");
        if(Button("加入分组…"))ImGui.OpenPopup("##galleryGroup");
        if(ImGui.BeginPopup("##galleryGroup"))
        {
            ItemGroupMenu([id]);ImGui.EndPopup();
        }
    }

    private void DrawCollectionPlaces(uint id,IReadOnlyList<ExhibitLocation> locations,bool fromSearch)
    {
        for(int i=0;i<locations.Count;i++)
        {
            var place=locations[i];
            if(fromSearch && place.Source==ExhibitSource.Storage)continue;
            ImGui.PushID(i);
            try
            {
                if(place.Storage is {} l)
                {
                    string label=l.Store.Cached || Ordered(l.Store.Key)?WorkspaceLayout.SlotLabel(l.Store.Key,l.Store.Slots.Length,l.Slot):"原槽 "+(l.Slot+1);
                    if(Button($"{Label(l.Store.Key)} · {label}"))
                    {
                        Navigate(0);view=l.Store.Key;page=l.Slot/35;search=id.ToString();changesOnly=false;
                        Select(id,l.Slot);return;
                    }
                    Flow(120*Scale);ImGui.TextDisabled($"{l.Item.Grade} ×{place.Count}"+(l.Included?"":" · 未参与"));
                    ImGui.TextDisabled((place.Cached?"缓存 ":"实读 ")+$"{l.Store.Time:MM-dd HH:mm}"+(l.Item.Locked?" · 已保护":""));
                }
                else if(place.Source==ExhibitSource.Equipment)
                {
                    if(place.Label.StartsWith("兵装库",StringComparison.Ordinal))
                    {
                        if(Button(place.Label)){Navigate(ArmoryPage);armorSearch=id.ToString();return;}
                    }
                    else Hint(place.Label);
                    Flow("实读");ImGui.TextDisabled("实读");
                }
                else
                {
                    bool cabinet=place.Source==ExhibitSource.Cabinet;
                    string text=cabinet?"收藏柜":$"投影台 · 槽位 {place.Slot+1}";
                    if(fromSearch || galleryTab!=(cabinet?5:4))
                    {
                        if(Button(text)){OpenGalleryStore(cabinet,id);return;}
                    }
                    else Hint(text);
                    Flow(155*Scale);
                    string time=cabinet?$"{cabinetCache?.ReadAt?.LocalDateTime:MM-dd HH:mm}":$"{DresserData?.Seen.ToLocalTime():MM-dd HH:mm}";
                    ImGui.TextDisabled((place.Cached?"缓存 ":"实读 ")+time);
                    if(place.Outfit!=0)ImGui.TextWrapped("套装 · "+Name(place.Outfit));
                    if(!cabinet && !fromSearch && galleryTab==4)ImGui.TextDisabled("槽位为内部编号，游戏内请按名称查找。");
                }
            }
            finally{ImGui.PopID();}
        }
    }
}
