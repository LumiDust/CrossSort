using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly NotePeek peek=new();
    private bool noteDetailHovered;
    private List<NoteArea> inlineObstacles=[];
    private long nextInlineCheck;

    private void CloseInline()
    {
        peek.Reset();noteDetailHovered=false;nextInlineCheck=0;
    }

    // Read the live header anchor on each draw. The hit area is confined to
    // the badge; the native title, job controls and close button stay usable.
    private unsafe bool InlineBadge(RecipeNeeds needs,Vector2 size,Vector2 panel)
    {
        var book=gui.GetAddonByName<AddonRecipeNote>("RecipeNote");
        if(book==null || !book->IsVisible || !book->IsReady || book->RootNode==null)return false;
        var job=book->CurrentJobLevel;
        var root=book->RootNode;
        var header=NoteHeader.Measure(size,new(book->X,book->Y),book->GetScaledWidth(true),book->GetScale(),
            root->Width,root->ScaleX,job!=null && job->IsVisible()?new Vector2(job->ScreenX,job->ScreenY):null,
            job!=null?job->Height:0);
        int missing=needs.Short,take=needs.Take;
        bool partial=requiresRead || MissingScope;
        string state=partial?"待核对":missing==0 && take==0?
            needs.Craftable<noteTimes?"水晶不足":"已齐":
            string.Join("  ",new[]{take>0?$"待取 {take} 种":"",missing>0?$"缺 {missing} 种":""}.Where(s=>s.Length>0));
        string text=$"备料与补货   ×{noteTimes}   {state}"+(peek.Pinned?"  已固定":"");
        float limit=header.Right-header.Left;
        if(ImGui.CalcTextSize(text).X+24*Scale>limit)text="补货  "+state;
        if(ImGui.CalcTextSize(text).X+24*Scale>limit)text="补货";
        var extent=ImGui.CalcTextSize(text)+new Vector2(24*Scale,10*Scale);
        var at=header.Place(size,extent);
        ImGui.SetNextWindowPos(at);ImGui.SetNextWindowSize(extent);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize,Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize,0f);
        bool visible=ImGui.Begin("##CrossSortInlineNote",ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoMove|
            ImGuiWindowFlags.NoBackground|ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoSavedSettings);
        try
        {
            noteSummaryId=ImGui.GetCurrentContext().CurrentWindow.ID;
            if(!visible)return false;
            ImGui.InvisibleButton("##materials",extent);
            bool hover=ImGui.IsItemHovered();
            bool show=peek.Update(Environment.TickCount64,hover,ImGui.IsItemClicked(),noteDetailHovered);
            noteDetailHovered=false;
            var list=ImGui.GetWindowDrawList();
            var p=ImGui.GetItemRectMin();
            list.AddRectFilled(p,p+extent,ImGui.GetColorU32(Rgb(hover?colors.Active:colors.Field)),extent.Y/2);
            list.AddRect(p,p+extent,ImGui.GetColorU32(peek.Pinned?Gold:Rgb(colors.Edge)),extent.Y/2);
            list.AddText(p+new Vector2(12,5)*Scale,ImGui.GetColorU32(hover?Rgb(colors.Ink):
                partial || missing>0?Amber:take>0?Gold:Aqua),text);
            if(!show)return false;
        }
        finally {ImGui.End();ImGui.PopStyleVar(3);}
        long now=Environment.TickCount64;
        if(now>=nextInlineCheck)
        {
            inlineObstacles=NoteObstacles(size);
            nextInlineCheck=now+350;
        }
        var layout=NotebookLayout.UnderBadge(size,new(at,extent),
            new(new(book->X,book->Y),new(book->GetScaledWidth(true),book->GetScaledHeight(true))),
            panel,Scale,inlineObstacles);
        ImGui.SetNextWindowPos(layout.At);
        ImGui.SetNextWindowSize(layout.Size);
        return true;
    }
}
