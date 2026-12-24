using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record Palette(int Base,int Panel,int Field,int Ink,int Muted,int Edge,int Accent,int Active,int Gain,int Loss);
    private static readonly Palette[] Palettes=[
        new(0x282725,0x393734,0x48443e,0xfff6e6,0xd1c8b7,0x927d59,0xffd489,0x735932,0x7de0d5,0xffac74),
        new(0xf4e4cf,0xfff4df,0xe8d1b4,0x3f2a1c,0x775a43,0xb39268,0x774013,0xc7a066,0x006758,0xa44014),
        new(0x101841,0x1b2966,0x233881,0xf6f7ff,0xb8cbed,0x8998bd,0xffde98,0x4757a3,0x80eddb,0xffbc85),
        new(0x142b3e,0x1e3b51,0x2d4d63,0xf3fcff,0xbad3e1,0x63879f,0xffdf9e,0x356d89,0x80eddb,0xffb994)
    ];
    private static Vector4 Rgb(int v)=>new((v>>16&255)/255f,(v>>8&255)/255f,(v&255)/255f,1);
    private Palette colors=Palettes[0];
    private Vector4 Gold=>Rgb(colors.Accent);
    private Vector4 Aqua=>Rgb(colors.Gain);
    private Vector4 Amber=>Rgb(colors.Loss);
    private int pushedColors,pushedVars;
    private int lastTheme=-1;
    private unsafe void Style()
    {
        var stage=AtkStage.Instance();
        int theme=stage!=null && stage->AtkUIColorHolder!=null?stage->AtkUIColorHolder->ActiveColorThemeType:0;
        if(lastTheme!=theme)
        {
            log.Information($"CrossSort 当前游戏主题 {theme}");
            lastTheme=theme;
        }
        colors=Palettes[theme<Palettes.Length?theme:0];
        void C(ImGuiCol c,int value) {ImGui.PushStyleColor(c,Rgb(value));pushedColors++;}
        void F(ImGuiStyleVar v,float value) {ImGui.PushStyleVar(v,value*Scale);pushedVars++;}
        void V(ImGuiStyleVar v,float x,float y) {ImGui.PushStyleVar(v,new Vector2(x,y)*Scale);pushedVars++;}
        var t=colors;
        C(ImGuiCol.WindowBg,t.Base);C(ImGuiCol.ChildBg,t.Panel);C(ImGuiCol.PopupBg,t.Panel);
        C(ImGuiCol.Border,t.Edge);C(ImGuiCol.Separator,t.Edge);C(ImGuiCol.Text,t.Ink);C(ImGuiCol.TextDisabled,t.Muted);
        C(ImGuiCol.TitleBg,t.Field);C(ImGuiCol.TitleBgActive,t.Field);C(ImGuiCol.TitleBgCollapsed,t.Field);
        C(ImGuiCol.Button,t.Field);C(ImGuiCol.ButtonHovered,t.Active);C(ImGuiCol.ButtonActive,t.Active);
        C(ImGuiCol.FrameBg,t.Field);C(ImGuiCol.FrameBgHovered,t.Active);C(ImGuiCol.FrameBgActive,t.Active);
        C(ImGuiCol.Header,t.Field);C(ImGuiCol.HeaderHovered,t.Active);C(ImGuiCol.HeaderActive,t.Active);
        C(ImGuiCol.CheckMark,t.Accent);C(ImGuiCol.SliderGrab,t.Accent);C(ImGuiCol.PlotHistogram,t.Active);
        C(ImGuiCol.ScrollbarBg,t.Base);C(ImGuiCol.ScrollbarGrab,t.Edge);C(ImGuiCol.ScrollbarGrabHovered,t.Accent);
        C(ImGuiCol.ScrollbarGrabActive,t.Active);C(ImGuiCol.ResizeGrip,t.Edge);C(ImGuiCol.ResizeGripHovered,t.Accent);
        F(ImGuiStyleVar.WindowRounding,12);F(ImGuiStyleVar.ChildRounding,7);F(ImGuiStyleVar.FrameRounding,5);
        F(ImGuiStyleVar.WindowBorderSize,1.5f);F(ImGuiStyleVar.FrameBorderSize,1);F(ImGuiStyleVar.ChildBorderSize,1);
        F(ImGuiStyleVar.ScrollbarSize,10);F(ImGuiStyleVar.PopupRounding,7);
        V(ImGuiStyleVar.WindowPadding,13,11);V(ImGuiStyleVar.ItemSpacing,7,6);V(ImGuiStyleVar.FramePadding,10,5);
    }
    private void Unstyle()
    {
        if(pushedVars>0) ImGui.PopStyleVar(pushedVars);
        if(pushedColors>0) ImGui.PopStyleColor(pushedColors);
        pushedColors=pushedVars=0;
    }

    private static bool Panel(string key,float width,float height)=>
        ImGui.BeginChild(key,new Vector2(width,height),true);
    private static void EndPanel()=>ImGui.EndChild();
    private bool Primary(string title)
    {
        ImGui.PushStyleColor(ImGuiCol.Button,Rgb(0x805328));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered,Rgb(0x98612f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,Rgb(0x62401c));
        ImGui.PushStyleColor(ImGuiCol.Text,Rgb(0xfff1cb));
        ImGui.PushStyleColor(ImGuiCol.Border,Rgb(0xd4ac66));
        bool pressed=ImGui.Button(title);
        ImGui.PopStyleColor(5);return pressed;
    }
}
