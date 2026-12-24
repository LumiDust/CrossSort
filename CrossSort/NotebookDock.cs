using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private uint noteWindowId,noteSummaryId;
    private bool noteExpanded;
    private long nextLayout;
    private NotebookLayout noteLayout;
    private (Vector2,Vector2,Vector2,Vector2,float,NotePosition) layoutInputs;
    private static readonly string[] InventoryWindows=[
        "Inventory","InventoryLarge","InventoryExpansion","InventoryBuddy",
        "InventoryRetainer","InventoryRetainerLarge","ArmouryBoard","Character","RecipeTree","RecipeMaterialList"];

    private List<NoteArea> NoteObstacles(Vector2 screen)
    {
        var areas=new List<NoteArea>();
        // Read only frame-local rectangles. Do not keep window handles, names or contents.
        var ctx=ImGui.GetCurrentContext();
        if(!ctx.IsNull)
        {
            var windows=ctx.Windows;
            const ImGuiWindowFlags skip=ImGuiWindowFlags.ChildWindow|ImGuiWindowFlags.Popup|
                ImGuiWindowFlags.Tooltip|ImGuiWindowFlags.NoMouseInputs;
            for(int i=0;i<windows.Size;i++)
            {
                var w=windows[i];
                if(w.IsNull || w.ID==noteWindowId || w.ID==noteSummaryId ||
                   !(w.Active || w.WasActive) || w.Hidden || (w.Flags&skip)!=0)continue;
                var pos=w.Pos;var size=w.Size;
                if(size.X<24 || size.Y<12 || size.X>=screen.X*0.98f && size.Y>=screen.Y*0.98f ||
                    !float.IsFinite(pos.X+pos.Y+size.X+size.Y))continue;
                areas.Add(new(pos,size));
            }
        }
        foreach(var id in InventoryWindows)
        {
            var a=gui.GetAddonByName(id);
            if(!a.IsNull && a.IsVisible)areas.Add(new(new(a.X,a.Y),new(a.ScaledWidth,a.ScaledHeight)));
        }
        return areas;
    }

    private NotebookLayout DockNote(Vector2 screen,Vector2 pos,Vector2 book,Vector2 panel,NotePosition mode)
    {
        var input=(screen,pos,book,panel,Scale,mode);
        long now=Environment.TickCount64;
        if(input==layoutInputs && (now<nextLayout || ImGui.IsMouseDown(ImGuiMouseButton.Left)))return noteLayout;
        bool auto=mode is NotePosition.Auto or NotePosition.Summary;
        if(auto && now>=nextArtisanCheck)
        {
            nextArtisanCheck=now+3000;
            artisanLoaded=pi.InstalledPlugins.Any(p=>p.IsLoaded &&
                string.Equals(p.InternalName,"Artisan",StringComparison.OrdinalIgnoreCase));
        }
        var desired=NotebookLayout.Place(screen,pos,book,panel,Scale,artisanLoaded,mode,
            auto?NoteObstacles(screen):null,new Vector2(258*Scale,ImGui.GetFrameHeight()+12*Scale));
        nextLayout=now+300;
        if(auto && input==layoutInputs && ImGui.IsMouseHoveringRect(noteLayout.At,noteLayout.At+noteLayout.Size,false))
            return noteLayout;
        layoutInputs=input;
        return noteLayout=desired;
    }

    private void DrawNoteSummary(Formula formula,NotebookLayout layout)
    {
        ImGui.SetNextWindowPos(layout.At);
        ImGui.SetNextWindowSize(layout.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,new Vector2(5*Scale));
        bool show=ImGui.Begin("##CrossSortNoteSummary",ImGuiWindowFlags.NoDecoration|
            ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoSavedSettings);
        noteSummaryId=ImGui.GetCurrentContext().CurrentWindow.ID;
        try
        {
            if(!show)return;
            int missing=0,take=0;
            foreach(var (id,n) in new RecipeBatch(formula,noteTimes).DirectNeeds().Needs)
            {
                var demand=Restock.Count(noteIndex,settings,id,n);
                if(demand.Short>0)missing++;
                if(demand.Take>0)take++;
            }
            string summary=requiresRead || MissingScope?"库存未读全":missing==0 && take==0?"材料已齐":$"待取 {take} · 缺 {missing} 种";
            if(ImGui.Button($"备料 ×{noteTimes}    {summary}    展开",new Vector2(-1,0)))noteExpanded=true;
            if(ImGui.IsItemHovered())ImGui.SetTooltip($"{Name(formula.Product)}   点击查看材料和仓库位置，不会自动取料。");
        }
        finally{ImGui.End();ImGui.PopStyleVar();}
    }
}
