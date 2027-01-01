using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool Included(string key)=>key=="bag" || !settings.Exclude.Contains(key) &&
        (key=="bird"?settings.UseBird || stores.ContainsKey("bird") || retainerCache?.Rows.ContainsKey("bird")==true || settings.Routes.ContainsValue("bird") || settings.Overflow.Values.Any(x=>x.Contains("bird")):!settings.NoRetainers);
    private string StartLabel()
    {
        bool bird=Included("bird");
        if(settings.NoRetainers) return bird?"读取背包和鸟包":"不含雇员 · 刷新预览";
        if(roster.Count==0) return settings.Exclude.Any(x=>x!="bird")?"按范围读取并预览":"读取全部并预览";
        int count=roster.Keys.Count(Included);
        if(bird)return count==0?"读取背包和鸟包":$"读取 {count} 名雇员和鸟包";
        return count==0?"不含雇员 · 刷新预览":$"读取 {count} 名雇员并预览";
    }

    private unsafe void OpenScope()
    {
        if(demo) Reset(false);
        Open();Navigate(0);
        // Passive scope checks use the same ID and availability rules as manual updates.
        if(character!=0 && character==player.ContentId && !Visible("RetainerList") &&
           ReadRoster(RetainerManager.Instance()) is {} names)PublishRoster(names);
    }

    private void DrawListButtons()
    {
        if(!settings.BellShortcuts || character==0 || demo || gui.GameUiHidden || Running || sortDialog || !Visible("RetainerList")) return;
        var list=gui.GetAddonByName("RetainerList");
        var size=ImGui.GetIO().DisplaySize;
        var style=ImGui.GetStyle();
        float w=Math.Max(260*Scale,ImGui.CalcTextSize(SortModeLabel).X+ImGui.CalcTextSize("开始整理").X+
            2*(style.WindowPadding.X+style.FramePadding.X)+style.ItemSpacing.X+ImGui.GetFrameHeight()+4*Scale);
        float right=list.X+list.ScaledWidth;
        var x=right+w<size.X?right:Math.Max(0,list.X-w);
        var y=Math.Clamp(list.Y+24*Scale,0,Math.Max(0,size.Y-164*Scale));
        ImGui.SetNextWindowPos(new Vector2(x,y));
        bool visible=ImGui.Begin("##CrossSortAtBell",ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoDecoration|
            ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoFocusOnAppearing);
        try
        {
            if(!visible) return;
            ImGui.TextColored(Gold,"跨仓整理");
            Same();if(ImGui.SmallButton("整理预览")){OpenScope();return;}
            StartSortButton();
            if(Running || sortChoice.ReviewPending)return;
            if(Button("空间分析")){Open();Navigate(SpacePage);dirty=true;return;}
            Same();if(Button("刷新库存")){Open();section=0;StartTour();}
            if(!Running && production==null && settings.KitBatch(supplyTree,Info) is {} batch &&
                batch.Pickup!.Keys.Any(settings.CanRefill) && Button(KitButton))RefillKits(batch);
        }
        finally {ImGui.End();}
    }

    private void DrawTour(RetainerTour? job)
    {
        ImGui.SetNextWindowSize(new Vector2(555,188)*Scale,ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowCollapsed(false,ImGuiCond.Appearing);
        bool visible=ImGui.Begin("读取库存###CrossSortReading",ref opened);
        try
        {
            if(!visible) return;
            bool freeing=spaceRequest is {Active:true};
            if(freeing)ImGui.TextColored(Gold,$"腾空背包 · 目标 {spaceRequest!.Goal.FreeSlots} 格 · 只存不取");
            else if(native!=null)ImGui.TextColored(Gold,$"{native.Partner} 清单备料    取料完成后自动继续原清单");
            else if(pendingNote?.Batch.Withdrawal is {} pick && ipcRequest?.Quick is {} quick)
                ImGui.TextColored(Gold,$"快捷取货    {Name(pick.Id)} {pick.Grade} × {quick.Quantity}    取到背包");
            else if(pendingNote?.Batch is {FromKit:true,Pickup:{} kit})
                ImGui.TextColored(Gold,$"物资清单    核对 {kit.Count} 种物品");
            else if(pendingNote?.Batch is {External:true,Pickup:{} items})
                ImGui.TextColored(Gold,$"外部补货清单    核对 {items.Count} 种材料");
            else if(pendingNote is {Refill:true} request)
                ImGui.TextColored(Gold,$"读取完成后补货    {Name(request.Batch.Recipe.Product)}    制作 {request.Batch.Times} 次");
            if(Button(freeing?"停止腾空":"停止读取")) {EndTour(freeing?"腾空已停止，请核对背包。":"已停止。本轮快照未应用。");return;}
            Same();
            if(gate!=null){ImGui.TextColored(Gold,mountStatus!=""?mountStatus:gate.Status);return;}
            if(job==null)return;
            ImGui.TextColored(Gold,job.Current==null?job.Status:$"{job.Current.Name}   ·   {job.Status}");
            if(job.Queue.Count==0)
            {
                ImGui.TextWrapped(bellSession.Message.Length>0?bellSession.Message:"正在核对雇员名单和整理范围…");
                if(freeing)return;
                if(bellSession.Searching && bellTransit==null && allowBellWalk && settings.WalkToBell &&
                   settings.GearPath!=GearNavigation.Manual && settings.LeveTravel!=GearTravel.Manual &&
                   !settings.TravelToBell && bellNoLocal && gearPickup==null &&
                   Button($"开启跨图找铃（每批上限 {settings.TravelGilLimit:N0} 金币）"))
                {settings.TravelToBell=true;SavePreferences();}
                if(!allowBellWalk && bellSession.Searching && settings.WalkToBell &&
                    settings.GearPath!=GearNavigation.Manual && Button("自动找铃"))
                    tourWalkToBell=allowBellWalk=true;
                return;
            }
            ImGui.ProgressBar((float)job.ReadCount/job.Queue.Count,new Vector2(-1,20*Scale),
                $"{job.ReadCount} / {job.Queue.Count} 名已读取");
            ImGui.TextWrapped(string.Join("     ",job.Queue.Select(x=>x.Name+
                (staged.TryGetValue(x.Key,out var s)?$"  {s.Slots.Count(y=>y!=null)}/175":x.Key==job.Current?.Key?"  读取中":"  等待"))));
            ImGui.Separator();
            ImGui.TextDisabled(freeing?"核对后按保留规则自动存入。期间请勿切换雇员或存取物品。":
                section is 1 or 2 or 6 or SpacePage || EquipmentPage?"读取后自动更新当前页面。期间请勿切换雇员或存取物品。":"完成后自动显示整理预览。期间请勿切换雇员或存取物品。");
        }
        finally { ImGui.End(); }
    }

}
