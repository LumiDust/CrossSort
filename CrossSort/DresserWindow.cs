using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly Dictionary<uint,DresserSlot> transferPicks=[];
    private DresserReview? transferReview;
    private bool transferConsent;
    private string dresserNotice="";
    private long refreshDresserBlocks;
    private string transferWait="";
    private DresserSnapshot? transferSnapshot;
    private readonly Dictionary<uint,string> transferBlocks=[];
    private void ResetDresserReview()
    {
        transferPicks.Clear();transferReview=null;transferConsent=false;dresserNotice="";
        refreshDresserBlocks=0;transferSnapshot=null;transferBlocks.Clear();
    }

    private HashSet<uint> DresserReserved()
    {
        var ids=settings.KitGoals().Keys.ToHashSet();
        ids.UnionWith(settings.Targets.Keys);ids.UnionWith(supplyTree.Needs.Keys);
        ids.UnionWith(sessionLocks);
        return ids;
    }

    private string DresserBlock(DresserSlot item,DresserSnapshot snapshot,Dictionary<uint,int> carry,
        HashSet<uint> sets,HashSet<uint> reserved)
    {
        if(!ArmoireItems.Contains(item.Id))return "不在收藏柜目录";
        return DresserReview.Block(item,snapshot.Count(item.Id),carry.GetValueOrDefault(item.Id),
            cabinetCache?.Contains(item.Id),ArmoryLayout.Registered(item.Id,sets),
            settings.GearProtected(item.Id) || reserved.Contains(item.Id));
    }

    // This is only a convenience for selection. Re-evaluate from scratch at
    // review, at confirmation and on the framework thread before each request.
    private void RefreshDresserBlocks(DresserSnapshot snapshot)
    {
        long now=Environment.TickCount64;
        if(ReferenceEquals(transferSnapshot,snapshot) && now<refreshDresserBlocks)return;
        transferSnapshot=snapshot;refreshDresserBlocks=now+1000;transferBlocks.Clear();
        try
        {
            transferWait="请等待背包和兵装库就绪。若持续未就绪，请打开一次兵装库后重试。";
            if(!TryReadDresserCarry(out var carry,out _))return;
            var sets=RegisteredGear();var reserved=DresserReserved();
            foreach(var item in snapshot.Items)
                if(ArmoireItems.Contains(item.Id))transferBlocks[item.Id]=DresserBlock(item,snapshot,carry,sets,reserved);
        }
        catch(InvalidOperationException){transferBlocks.Clear();transferWait="无法核对当前角色的套装，请稍后重试。";}
    }

    private void DresserToolbar(DresserSnapshot snapshot,uint[] ids)
    {
        RefreshDresserBlocks(snapshot);
        bool any=ids.Any(id=>transferBlocks.GetValueOrDefault(id)=="");
        ImGui.BeginDisabled(!any);
        if(Button("全选可转存"))
            foreach(var x in snapshot.Items)
                if(transferBlocks.GetValueOrDefault(x.Id)=="" && ids.Contains(x.Id))transferPicks[x.Id]=x;
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered())ImGui.SetTooltip("勾选当前搜索结果中可转存的装备，包含其他分页。");
        Same();if(Button("清空")){transferPicks.Clear();dresserNotice="";}
        int hidden=transferPicks.Keys.Except(ids).Count();
        Flow(185*Scale);Hint($"已选 {transferPicks.Count} 件"+(hidden==0?"":$" · 含筛选外 {hidden} 件"));
        Flow("转存到收藏柜…");
        ImGui.BeginDisabled(transferPicks.Count==0);
        if(Primary("转存到收藏柜…"))
        {
            try
            {
                var slots=transferPicks.Values.OrderBy(s=>s.Slot).ToArray();
                int free=CheckDresserPlan(slots);
                transferReview=new(character,client.TerritoryType,Environment.TickCount64,settings.GearPath,
                    slots,free,!FreshCabinetRead || slots.Any(s=>cabinetCache?.Contains(s.Id)!=false));
                transferConsent=false;dresserNotice="";
            }
            catch(Exception ex){DresserProblem(ex);}
        }
        ImGui.EndDisabled();
        if(transferBlocks.Count==0 && ids.Length>0)ImGui.TextWrapped(transferWait);
        else if(dresserCache?.Legacy!=true && snapshot.Items.Any(x=>x.OutfitId==0 && x.Referenced==null))
            ImGui.TextWrapped("投影模板尚未核实。请在投影台查看一次投影模板，再返回装备列表。");
    }

    private string DresserCheckbox(uint id,DresserSnapshot snapshot)
    {
        string why=transferBlocks.GetValueOrDefault(id)??"等待核对";
        bool selected=transferPicks.TryGetValue(id,out var prior);
        var item=snapshot.Items.FirstOrDefault(x=>x.Id==id);
        if(selected && item!=prior)why="格位或状态已变化，请重新选择";
        ImGui.BeginDisabled(!selected && why!="");
        if(ImGui.Checkbox("##restore"+id,ref selected))
        {
            if(selected && why=="")transferPicks[id]=item;
            else transferPicks.Remove(id);
            dresserNotice="";
        }
        ImGui.EndDisabled();Same();
        return why;
    }

    private void DresserProblem(Exception ex)
    {
        if(ex is not InvalidOperationException)log.Warning(ex,"CrossSort 转存预检失败");
        dresserNotice=ex is InvalidOperationException?ex.Message:"无法核对装备或游戏窗口，请刷新后再试。";
        transferReview=null;transferConsent=false;refreshDresserBlocks=0;
    }

    private void DrawDresserReview(DresserReview review)
    {
        if(Button("返回修改")){transferReview=null;transferConsent=false;return;}
        Flow(310*Scale);Hint($"投影台 → 收藏柜    {review.Slots.Length} 件    背包空位 {review.Free} 格");
        ImGui.TextColored(Aqua,$"预计 {review.EstimatedWaves} 批 · 首批 {Math.Min(review.Slots.Length,review.Free)} 件    整单只确认一次");
        ImGui.TextWrapped((review.CheckCabinet?"先开柜核实收录，再前往投影台。":"本次登录已核对收藏柜。")+
            "每批收纳后按实际空位取下一批。"+
            $"移动方式 · {GearNavNames[(int)review.Path]}，仅限当前区域。");
        if(Panel("##dresserReview",0,Math.Max(115*Scale,ImGui.GetContentRegionAvail().Y-145*Scale)))
        {
            foreach(var s in review.Slots)
            {
                StockIcon(s.Id);Text(Name(s.Id));
                Flow(235*Scale);ImGui.TextDisabled($"投影台槽位 {s.Slot+1}   ·   未染色   ·   独立装备");
            }
        }
        EndPanel();
        ImGui.TextWrapped((review.Path==GearNavigation.Manual?"请自行靠近目标。":"将按需移动角色。")+
            "往返时会关闭投影台或收藏柜。耐久不足会跳过，收纳后仍无空位才停止取件。收纳会重置精炼度并移除队徽。已取出的装备不会自动放回，重新存入投影台可能消耗幻象棱晶。");
        ImGui.Checkbox("我已核对以上装备，同意取出并收纳",ref transferConsent);
        long now=Environment.TickCount64;
        bool expired=now-review.Started>=90000;
        if(expired)ImGui.TextColored(Amber,"清单已过期，请返回重新核对。");
        else
        {
            Flow("确认转存 999 件");
            ImGui.BeginDisabled(!transferConsent || now-review.Started<1000);
            if(Primary($"确认转存 {review.Slots.Length} 件"))
                try{StartDresserTransfer(review,now);}
                catch(Exception ex){DresserProblem(ex);}
            ImGui.EndDisabled();
        }
    }
}
