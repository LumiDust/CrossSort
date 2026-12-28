using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    // Paint on the foreground layer so crossing child windows never clips
    // the moving row or steals input from its target.
    private void DragCard(Options o)
    {
        ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        var pen=ImGui.GetForegroundDrawList();
        var mouse=ImGui.GetMousePos();
        float line=ImGui.GetTextLineHeight();
        var size=new Vector2(240*Scale,2*line+19*Scale);
        var pos=mouse+new Vector2(15,12)*Scale;
        var screen=ImGui.GetIO().DisplaySize;
        if(pos.X+size.X>screen.X)pos.X=mouse.X-size.X-14*Scale;
        if(pos.Y+size.Y>screen.Y)pos.Y=mouse.Y-size.Y-12*Scale;
        pos=Vector2.Max(pos,Vector2.Zero);
        var shade=new Vector2(3,4)*Scale;
        pen.AddRectFilled(pos+shade,pos+size+shade,0x44000000,6*Scale);
        pen.AddRectFilled(pos,pos+size,ImGui.GetColorU32(Rgb(colors.Panel)),6*Scale);
        pen.AddRect(pos,pos+size,ImGui.GetColorU32(Aqua),6*Scale,ImDrawFlags.None,1.5f*Scale);
        for(int i=0;i<3;i++)
            pen.AddLine(pos+new Vector2(9,11+i*4)*Scale,pos+new Vector2(18,11+i*4)*Scale,ImGui.GetColorU32(Aqua),2*Scale);
        string name=depotSelection.Count>1?$"已选 {depotSelection.Count} 组":o.GroupName(movingGroup);
        pen.AddText(pos+new Vector2(25,6)*Scale,ImGui.GetColorU32(Rgb(colors.Ink)),FitDepotLabel(name,size.X-34*Scale));
        pen.AddText(pos+new Vector2(10,line/Scale+11)*Scale,ImGui.GetColorU32(Aqua),
            FitDepotLabel(dropHint==""?"上下调整顺序 · 跨仓更改去向":dropHint,size.X-20*Scale));
    }

    private static IEnumerable<int> Peers(Options o,List<DepotRow> rows,DepotRow anchor)=>
        rows.Where(r=>!r.Summary && r.Depth==anchor.Depth && (r.Depth==0 || o.ParentOf(r.Id)==o.ParentOf(anchor.Id)))
            .Select(r=>r.Id);

    private void InsertTarget(string key,List<DepotRow> rows,int index,Vector2 pos,Vector2 end,ShelfProposal? draft=null)
    {
        if(!draggingGroup || movingGroup==0 || movingFrom!=key || rows[index].Summary)return;
        float gap=ImGui.GetStyle().ItemSpacing.Y/2;
        float tail=index==rows.Count-1?Math.Max(gap,ImGui.GetContentRegionAvail().Y+2*gap):gap;
        if(!ImGui.IsMouseHoveringRect(pos-new Vector2(0,gap),end+new Vector2(0,tail)))return;
        var anchor=rows[index];
        var o=draft?.Rules??settings;
        bool after=ImGui.GetMousePos().Y>=(pos.Y+end.Y)/2;
        var order=Options.InsertRows(Peers(o,rows,anchor),depotSelection.Ids,anchor.Id,after);
        if(order==null)return;
        float y=after?end.Y:pos.Y;
        var pen=ImGui.GetForegroundDrawList();
        pen.AddLine(new(pos.X,y),new(end.X,y),ImGui.GetColorU32(Aqua),2*Scale);
        pen.AddCircleFilled(new(pos.X+3*Scale,y),3*Scale,ImGui.GetColorU32(Aqua));
        dropHint=$"本仓第 {order.IndexOf(movingGroup)+1} 位 · 越靠上越优先";
        if(!ImGui.IsMouseReleased(ImGuiMouseButton.Left))return;
        if(draft!=null)draft.Reorder(key,order);
        else {settings.SetLocalRows(key,order);Change();}
        movingGroup=0;draggingGroup=false;
    }
    private void DragScroll()
    {
        if(movingGroup==0 || !draggingGroup || !ImGui.IsMouseDown(ImGuiMouseButton.Left))return;
        var pos=ImGui.GetWindowPos();
        var end=pos+ImGui.GetWindowSize();
        if(!ImGui.IsMouseHoveringRect(pos,end))return;
        float y=ImGui.GetMousePos().Y;
        int direction=y<pos.Y+16*Scale?-1:y>end.Y-16*Scale?1:0;
        if(direction!=0)ImGui.SetScrollY(Math.Clamp(ImGui.GetScrollY()+direction*230*Scale*ImGui.GetIO().DeltaTime,0,ImGui.GetScrollMaxY()));
    }
}
