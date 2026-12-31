using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    // A tab changes the view. Reserve filled actions for commands.
    private bool ViewTab(string label,bool selected)
    {
        ImGui.PushStyleColor(ImGuiCol.Button,selected?Rgb(colors.Panel):Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered,Rgb(colors.Field));
        ImGui.PushStyleColor(ImGuiCol.Text,selected?Aqua:Rgb(colors.Ink));
        bool pressed=ImGui.Button(label);
        ImGui.PopStyleColor(3);
        if(selected)
        {
            var a=ImGui.GetItemRectMin();var b=ImGui.GetItemRectMax();
            ImGui.GetWindowDrawList().AddLine(new(a.X+5*Scale,b.Y-Scale),new(b.X-5*Scale,b.Y-Scale),ImGui.GetColorU32(Aqua),2*Scale);
        }
        return pressed;
    }

    private static void NumericCell(string text,Vector4? color=null)
    {
        float extra=ImGui.GetContentRegionAvail().X-ImGui.CalcTextSize(text).X;
        if(extra>0)ImGui.SetCursorPosX(ImGui.GetCursorPosX()+extra);
        if(color is {} ink)ImGui.TextColored(ink,text);
        else Text(text);
        if(extra<0 && ImGui.IsItemHovered())ImGui.SetTooltip(text);
    }

    private static void LedgerHeaders(int columns,params int[] numeric)
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        for(int i=0;i<columns;i++)
        {
            if(!ImGui.TableNextColumn())continue;
            string name=ImGui.TableGetColumnName();
            if(numeric.Contains(i))NumericCell(name);
            else Text(name);
        }
    }

    private void NavGlyph(int id,Vector2 origin,uint ink)
    {
        var pen=ImGui.GetWindowDrawList();
        float unit=Scale;
        Vector2 P(float x,float y)=>origin+new Vector2(x,y)*unit;
        void Line(float x,float y,float u,float v)=>pen.AddLine(P(x,y),P(u,v),ink,1.45f*unit);
        void Box(float x,float y,float u,float v)=>pen.AddRect(P(x,y),P(u,v),ink,1.3f*unit,ImDrawFlags.None,1.4f*unit);
        void Ring(float x,float y,float r)=>pen.AddCircle(P(x,y),r*unit,ink,20,1.45f*unit);
        switch(id)
        {
            case 0:
                Box(1,1,7,7);Box(10,1,16,7);Box(1,10,7,16);Box(10,10,16,16);break;
            case 1:
                Line(1,5,8.5f,1);Line(8.5f,1,16,5);Line(1,5,8.5f,9);Line(8.5f,9,16,5);
                Line(1,9,8.5f,13);Line(8.5f,13,16,9);Line(1,13,8.5f,17);Line(8.5f,17,16,13);break;
            case SpacePage:
                Line(1,16,17,16);Box(2,9,5,14);Box(8,5,11,14);Box(14,1,17,14);break;
            case 6:
                Ring(7,7,6);Line(11,11,17,17);break;
            case GearPage:
                Line(2,4,9,1);Line(9,1,16,4);Line(2,4,3,11);Line(3,11,9,17);
                Line(16,4,15,11);Line(15,11,9,17);Line(9,5,9,13);break;
            case LevePage:
                Box(3,1,15,17);Line(6,5,12,5);Line(6,9,12,9);Line(6,13,9,13);break;
            case ArmoryPage:
                Line(6,2,2,5);Line(2,5,1,9);Line(1,9,5,9);Line(5,9,5,16);Line(5,16,13,16);
                Line(13,16,13,9);Line(13,9,17,9);Line(17,9,16,5);Line(16,5,12,2);
                Line(12,2,9,6);Line(9,6,6,2);break;
            case CompanyPage:
                Ring(9,6,5);Ring(9,6,2);Line(6,10,4,17);Line(4,17,9,14);
                Line(9,14,14,17);Line(14,17,12,10);break;
            case GalleryPage:
                Line(2,2,9,4);Line(9,4,16,2);Line(16,2,16,14);Line(16,14,9,16);
                Line(9,16,2,14);Line(2,14,2,2);Line(9,4,9,16);break;
            case CabinetPage:
                Box(1,1,17,16);Line(9,1,9,16);Line(6,7,6,10);Line(12,7,12,10);break;
            case 3:
                Box(1,2,16,7);Box(1,11,16,16);Line(5,2,5,7);Line(5,11,5,16);break;
            case 2:
                Box(2,5,16,16);Line(6,5,6,2);Line(6,2,12,2);Line(12,2,12,5);
                Line(2,9,16,9);Line(9,9,9,12);break;
            case SettingsPage:
                Line(1,5,4,5);Ring(6,5,2);Line(8,5,17,5);
                Line(1,13,10,13);Ring(12,13,2);Line(14,13,17,13);break;
        }
    }
}
