namespace CrossSort;

// Logical pixels, before applying Dalamud's UI scale. Keep all six standard
// stores on one line when possible and divide extra rows evenly.
internal static class WorkspaceLayout
{
    internal static int Columns(float width,int count,float minimum,int limit)
    {
        int fit=Math.Clamp((int)((width+7)/(minimum+7)),1,limit);
        if(count<=fit)return Math.Max(1,count);
        int rows=(count+fit-1)/fit;
        return (count+rows-1)/rows;
    }

    internal static bool Fits(float space,float item,float gap)=>space>=item+gap;

    // Narrow panes share a column. Reserve useful height for both panes even
    // when the workspace must scroll. Wide windows give both the full height.
    internal static (bool Stacked,float Width,float Height,float Detail) Split(
        float width,float height,float listMin,float listMax,float detailMin,float fraction)
    {
        bool stack=width<listMin+detailMin+7;
        if(!stack)return (false,Math.Clamp(width*fraction,listMin,Math.Min(listMax,width-detailMin-7)),
            Math.Max(290,height),Math.Max(290,height));
        float top=Math.Clamp(height*0.42f,206,370);
        return (true,width,top,Math.Max(240,height-top-6));
    }

    internal static bool SideBySideRules(float width)=>width>=1060;
    internal static bool StackInspector(float width)=>width<713;
    internal static float Sidebar(float width)=>width<895?113:132;
    internal static float Cell(float width,float height)=>
        Math.Clamp(Math.Min((width-(StackInspector(width)?91:403))/10,(height-83)/7),31,56);
    internal static (bool Stacked,float Label,float Control) Preference(float width)
    {
        if(width<558)return (true,width,width);
        float control=Math.Clamp(width*0.39f,244,320);
        return (false,width-control-24,control);
    }

    internal static string CapacityLabel(int before,int? after,int total)=>after==null?"未参与":
        before==after?$"{before} / {total}":$"{before} → {after} / {total}";

    // Location labels must match the tabs in the preview, including search results
    // that point to the last two pages of an expanded saddlebag.
    internal static string PageLabel(string key,int capacity,int page)=>
        key=="bird" && capacity==SaddleLayout.Expanded?
            (page<2?"普通 ":"扩展 ")+(page%2+1):$"第 {page+1} 页";
    internal static string SlotLabel(string key,int capacity,int slot)
    {
        string page=PageLabel(key,capacity,slot/35);
        return key=="bird" && capacity==SaddleLayout.Expanded?
            $"{page} · 第 {slot%35+1} 格":$"{page} {slot%35+1} 格";
    }

    internal static float NavigationRow(float height)=>Math.Clamp((height-135)/10,26,36);
}
