using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace CrossSort;

public sealed partial class Plugin
{
    private const int ExchangePage=6;
    private const int DutyGalleryPage=7;
    private static readonly string[] GalleryTabs=["战斗肝武","零式武器","绝武","生产采集","投影台","收藏柜","兑换筹备","副本套装"];
    private int galleryTab,galleryFilter,roomPage;
    private string gallerySearch="",gallerySeries="";
    private bool galleryHistory=true,resetGalleryScroll;
    private uint galleryId,lastGalleryDetail;
    private WeaponPage? galleryMatches;
    private void SelectGalleryTab(int tab)
    {
        ResetDresserReview();
        ResetExchangeView();
        galleryTab=tab;galleryId=lastGalleryDetail=0;gallerySearch=gallerySeries="";
        galleryFilter=roomPage=0;resetGalleryScroll=true;
        dutyFocus=0;dutyCategory=dutyGearFilter=0;
    }
    private void OpenGalleryStore(bool cabinet,uint id=0)
    {
        Navigate(GalleryPage);
        SelectGalleryTab(cabinet?5:4);
        if(id!=0){gallerySearch=id.ToString();galleryId=id;}
    }

    private void DrawGallery()
    {
        if(dirty){Hint("正在核对仓库记录…");return;}
        var index=GalleryInventory();
        for(int i=0;i<GalleryTabs.Length;i++)
        {
            string label=i==ExchangePage && settings.TrackedWeapons.Count>0
                ?$"兑换筹备  {settings.TrackedWeapons.Count}":GalleryTabs[i];
            if(i!=0)Flow(label);
            if(ViewTab(label,galleryTab==i) && i!=galleryTab)SelectGalleryTab(i);
        }
        ImGui.Separator();
        if(collectionWarning!="")ImGui.TextColored(Amber,collectionWarning);
        if(demo)ImGui.TextDisabled("示例库存 · 不写入角色收藏记录");
        if(galleryTab is 4 or 5){DrawGalleryStore(index,galleryTab==5);return;}
        if(galleryTab==DutyGalleryPage){DrawDutyGallery(index);return;}
        if(!ReadWeaponCatalog())
        {
            Hint($"正在建立武器图鉴…  已识别 {galleryWeapons.Count:N0} 件");
            return;
        }
        if(galleryTab==ExchangePage)DrawExchangeView(index);
        else DrawWeaponGallery(index);
    }

    private bool GallerySearchBox(float width,string hint)
    {
        ImGui.SetNextItemWidth(width*Scale);
        bool change=ImGui.InputTextWithHint("##gallerySearch",hint,ref gallerySearch,64);
        if(gallerySearch!="")
        {
            Flow("清除");
            if(Button("清除")){gallerySearch="";change=true;}
        }
        if(change){galleryId=0;roomPage=0;resetGalleryScroll=true;}
        return change;
    }
    private void GalleryFilter(string[] labels)
    {
        Flow(126*Scale);ImGui.SetNextItemWidth(126*Scale);
        if(!ImGui.BeginCombo("##collectionFilter",labels[galleryFilter]))return;
        for(int i=0;i<labels.Length;i++)
            if(ImGui.Selectable(labels[i],i==galleryFilter)){galleryFilter=i;galleryId=0;roomPage=0;resetGalleryScroll=true;}
        ImGui.EndCombo();
    }
    private static bool GalleryMatch(string text,string query)=>text.Contains(query,StringComparison.OrdinalIgnoreCase);

    private void DrawWeaponGallery(CollectionIndex index)
    {
        string family=GalleryTabs[galleryTab];
        bool Seen(uint id)=>CollectionIndex.Matches(index.State(id),galleryHistory);
        ImGui.SetNextItemWidth(224*Scale);
        if(ImGui.BeginCombo("##gallerySeries",gallerySeries==""?"全部系列":gallerySeries))
        {
            if(ImGui.Selectable("全部系列",gallerySeries=="")){gallerySeries="";resetGalleryScroll=true;}
            foreach(var g in galleryTracks.Where(t=>t.Entries[0].Family==family).GroupBy(t=>t.Series))
                if(ImGui.Selectable($"{g.Key}    {g.Count(t=>t.Complete(Seen))}/{g.Count()}",g.Key==gallerySeries))
                {gallerySeries=g.Key;resetGalleryScroll=true;}
            ImGui.EndCombo();
        }
        Flow(177*Scale);GallerySearchBox(177,"职业、武器名或 ID");
        GalleryFilter(["全部职业",galleryHistory?"有记录":"有位置","尚未集齐","仅有复制品","多处或多件","已保护"]);
        Flow("收藏记录");
        if(ViewTab("收藏记录",galleryHistory)){galleryHistory=true;resetGalleryScroll=true;}
        Flow("最近位置");
        if(ViewTab("最近位置",!galleryHistory)){galleryHistory=false;resetGalleryScroll=true;}
        if(gallerySeries!="" || gallerySearch!="")
        {
            Flow("关注筛选结果…");
            if(Button("关注筛选结果…"))ImGui.OpenPopup("##trackVisible");
        }
        var query=new WeaponQuery(family,gallerySeries,gallerySearch,galleryFilter,galleryHistory);
        if(galleryMatches!=null && galleryMatches.Query!=query)galleryId=0;
        if(galleryMatches?.Index!=index || galleryMatches.Query!=query)
            galleryMatches=new WeaponPage(index,query).Build(galleryTracks,Name,settings.ProtectedGear.Contains);
        var result=galleryMatches;
        DrawTrackGroup(result,index);
        Hint(result.Summary);
        if(ImGui.IsItemHovered())ImGui.SetTooltip("按当前筛选的系列和职业统计。骑士最高阶需剑盾齐全。\n各阶段按独立物品计数，不推定已获得前置阶段。");
        ImGui.TextDisabled(galleryHistory?"含历史和缓存，未记录不代表从未获得。":"仅按最近一次读取的位置统计，含缓存。");
        GalleryCoverage();
        var (active,pick)=result.Selection(galleryId);
        if(active==null){ImGui.TextDisabled("当前筛选下没有匹配的装备。");return;}
        galleryId=pick;
        var panes=Panes(315,1500,328,0.65f);
        if(Panel("##weaponGrid",panes.Width,panes.Height))
        {
            if(resetGalleryScroll){ImGui.SetScrollY(0);resetGalleryScroll=false;}
            foreach(var g in result.Groups)
            {
                int completed=g.Complete;
                ImGui.TextColored(Gold,$"{g.Label}    {completed} / {g.Cards.Length}");
                float available=ImGui.GetContentRegionAvail().X;
                var origin=ImGui.GetCursorScreenPos();
                ImGui.Dummy(new(available,3*Scale));
                var draw=ImGui.GetWindowDrawList();
                draw.AddRectFilled(origin,origin+new Vector2(available,3*Scale),ImGui.GetColorU32(Rgb(colors.Field)));
                if(completed!=0)draw.AddRectFilled(origin,origin+new Vector2(available*completed/g.Cards.Length,3*Scale),ImGui.GetColorU32(Aqua));
                int cols=Math.Max(1,(int)((available+7*Scale)/(164*Scale))),n=0;
                float width=MathF.Floor((available-(cols-1)*ImGui.GetStyle().ItemSpacing.X)/cols);
                foreach(var card in g.Cards)
                {
                    if(n++%cols!=0)Same();
                    string title=card.Track.Entries.Any(x=>settings.TrackedWeapons.Contains(x.Id))?
                        "★ "+card.Track.Job:card.Track.Job;
                    if(GalleryCard(card.Item.Id,width,title,card.State,card.Track==active,card.Complete,card.Seen))
                    {active=card.Track;galleryId=card.Item.Id;}
                }
            }
        }
        EndPanel();if(!panes.Stacked)Same();
        if(Panel("##weaponDetails",0,panes.Detail))
        {
            if(lastGalleryDetail!=galleryId){ImGui.SetScrollY(0);lastGalleryDetail=galleryId;}
            var chosen=active.Entries.First(x=>x.Id==galleryId);
            ImGui.TextColored(Gold,$"{active.Job}  ·  {chosen.Stage}"+(chosen.Replica?"  ·  复制品":""));
            DrawWeaponGoal(chosen);
            if(galleryTab==ExchangePage){EndPanel();return;}
            DrawExhibit(index,galleryId);
            if(section==GalleryPage && galleryTab<4 && active.Entries.Length>1)
            {
                ImGui.Separator();
                Text(active.Final.Length>1?"阶段与部位 · 剑盾分别记录":"阶段与复制品");
                foreach(var e in active.Entries)
                {
                    string stage=e.Stage+(e.Replica?" · 复制品":"");
                    if(active.Final.Length>1)stage+=Info(e.Id).Category==11?" · 盾":" · 剑";
                    ExhibitRow(e.Id,stage,GalleryState(index,e.Id),index.State(e.Id)!=ExhibitState.Unknown);
                }
            }
        }
        EndPanel();
    }

    private bool GalleryCard(uint id,float width,string job,string detail,bool selected,bool complete,bool found)
    {
        var start=ImGui.GetCursorScreenPos();
        float line=ImGui.GetTextLineHeight();
        var size=new Vector2(width,Math.Max(57*Scale,line*2+17*Scale));
        bool clicked=ImGui.InvisibleButton("##exhibit"+id,size);
        if(!ImGui.IsItemVisible())return false;
        var draw=ImGui.GetWindowDrawList();
        bool hover=ImGui.IsItemHovered();
        var ink=selected || complete?Aqua:found?Gold:Rgb(colors.Muted);
        var bg=Vector4.Lerp(Rgb(colors.Panel),selected?Aqua:Rgb(colors.Field),selected?0.14f:hover?0.82f:0.4f);
        draw.AddRectFilled(start,start+size,ImGui.GetColorU32(bg),5*Scale);
        if(selected)draw.AddRect(start,start+size,ImGui.GetColorU32(Aqua),5*Scale);
        float side=size.Y-16*Scale;
        var image=start+new Vector2(8*Scale);
        var tex=textures.GetFromGameIcon(new GameIconLookup(Info(id).Icon,false,true)).GetWrapOrEmpty();
        draw.AddImage(tex.Handle,image,image+new Vector2(side),Vector2.Zero,Vector2.One,
            ImGui.GetColorU32(new Vector4(1,1,1,found?1:0.45f)));
        var pos=image+new Vector2(side+8*Scale,0);
        draw.AddText(pos,ImGui.GetColorU32(Rgb(colors.Ink)),job);
        draw.AddText(pos+new Vector2(0,line+3*Scale),ImGui.GetColorU32(ink),FitDepotLabel(detail,width-side-26*Scale));
        if(hover)ImGui.SetTooltip($"{Name(id)}   ·   {detail}\n点击查看阶段和存放位置");
        ItemGroupPopup(id,"exhibit");
        return clicked;
    }

    private void GalleryCoverage()
    {
        List<string> missing=[];
        if(!collectionEquipment.Ready)missing.Add("穿戴及兵装库");
        if(DresserData==null)missing.Add("投影台");
        if(cabinetCache?.ReadAt==null)missing.Add("收藏柜");
        if(InventoryView.Missing(_=>true,true).Any() || requiresRead)missing.Add("部分仓库");
        if(missing.Count==0 || demo)return;
        string label="待核对  "+string.Join("、",missing);
        Flow(label);ImGui.TextColored(Amber,label);
        if(ImGui.IsItemHovered())ImGui.SetTooltip("手动打开投影台或收藏柜的装备列表即可同步。\n雇员和鸟包请在整理预览中刷新库存。");
    }
}
