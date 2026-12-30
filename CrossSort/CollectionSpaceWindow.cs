using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private CollectionSpace? collectionSpace;
    private HashSet<uint>? spaceCatalog;
    private (CollectionIndex Index,uint[] Ids,long Checked,bool Cabinet,bool? Room)? spaceSummaryKey;
    private HashSet<uint> spaceCandidates=[];

    private CollectionSpace SpaceFor(CollectionIndex index)
    {
        if(collectionSpace?.Index!=index)collectionSpace=new(index);
        // The existing selection checks already read all carried items and
        // registered gearsets together, throttled to one scan per second.
        if(GalleryReady && DresserLive && index.Dresser is {} snapshot)RefreshDresserBlocks(snapshot);
        return collectionSpace;
    }

    private bool? SpaceInBag()=>!requiresRead && Ordered("bag") &&
        stores.TryGetValue("bag",out var bag) && !bag.Cached && bag.Slots.Length==140?bag.Slots.Contains(null):null;

    private CollectionCheck SpaceCheck(uint id,bool? room)
    {
        string? block=transferBlocks.GetValueOrDefault(id);
        if(block==null && transferWait!="")block=transferWait;
        return new((spaceCatalog??=ArmoireItems.ToHashSet()).Contains(id),cabinetCache?.Contains(id),
            cabinetReady || FreshCabinetRead,ReservedGear(id),room,block);
    }

    private void DrawSpaceSummary(CollectionIndex index,uint[] ids)
    {
        if(!GalleryReady || index.Dresser==null || ids.Length==0)
        {
            spaceSummaryKey=null;spaceCandidates.Clear();return;
        }
        var space=SpaceFor(index);
        bool? room=SpaceInBag();
        var key=(index,ids,refreshDresserBlocks,cabinetReady || FreshCabinetRead,room);
        if(spaceSummaryKey!=key)
        {
            spaceSummaryKey=key;
            spaceCandidates=space.Candidates(ids,id=>SpaceCheck(id,room));
        }
        ImGui.TextDisabled($"当前筛选 · 预计可腾出投影台 {spaceCandidates.Count} 格 · 仅计已核对的独立装备");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("包含全部分页。多件记录仅供核对，不按重复件数计算空位。\n需先开柜核对，再打开投影台。实际收纳仍需确认。");
    }

    private bool DrawExhibitSpace(CollectionIndex index,uint id,IReadOnlyList<ExhibitLocation> rows)
    {
        if(!GalleryReady)return false;
        bool dresser=rows.Any(r=>r.Source==ExhibitSource.Dresser);
        bool multiple=index.Multiple(id);
        if(!dresser && !multiple && !ReservedGear(id))return false;
        var estimate=SpaceFor(index).Inspect(id,SpaceCheck(id,SpaceInBag()));
        string evidence=$"实读 {estimate.Read} 处 · 缓存 {estimate.Cached} 处";
        if(multiple)
        {
            ImGui.TextColored(Amber,(estimate.Cached>0?"疑似重复":"多件记录")+" · "+evidence);
            if(estimate.Cached>0)ImGui.TextWrapped("不同时间的记录可能指向同一件。");
        }
        else ImGui.TextDisabled(evidence);
        if(estimate.Savings==0)
        {
            ImGui.TextWrapped((dresser?"投影台转存暂计 0 格 · ":"")+estimate.Reason);
            return false;
        }
        ImGui.TextColored(Aqua,"转存收藏柜后，预计腾出投影台 1 格");
        ImGui.TextWrapped("本次登录已核对收藏柜。需留 1 格中转，取出后仍要核对耐久。");
        if(galleryTab==4 && galleryFilter==6)return false;
        if(!Button("查看投影台转存条件"))return false;
        if(galleryTab!=4)OpenGalleryStore(false,id);
        galleryFilter=6;gallerySearch=id.ToString();galleryId=id;roomPage=0;resetGalleryScroll=true;
        return true;
    }
}
