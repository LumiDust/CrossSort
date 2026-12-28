using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record Palette(int Base,int Panel,int Field,int Ink,int Muted,int Edge,int Accent,int Active,int Gain,int Loss);
    private static readonly Palette[] Palettes=[
        new(0x282725,0x393734,0x48443e,0xfff6e6,0xd1c8b7,0x927d59,0xffd489,0x735932,0x7de0d5,0xffac74),
        new(0xf1e5d2,0xfff7e7,0xe7d5b9,0x352b26,0x705c49,0xb79c76,0x784819,0xd1b47e,0x006859,0x9b401f),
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
    private unsafe void ReadGamePalette()
    {
        var stage=AtkStage.Instance();
        int theme=stage!=null && stage->AtkUIColorHolder!=null?stage->AtkUIColorHolder->ActiveColorThemeType:0;
        if(lastTheme!=theme)
        {
            log.Information($"CrossSort 当前游戏主题 {theme}");
            lastTheme=theme;
        }
        colors=Palettes[(uint)theme<Palettes.Length?theme:0];
    }
    private void Style()
    {
        ReadGamePalette();
        void C(ImGuiCol c,int value) {ImGui.PushStyleColor(c,Rgb(value));pushedColors++;}
        void F(ImGuiStyleVar v,float value) {ImGui.PushStyleVar(v,value*Scale);pushedVars++;}
        void V(ImGuiStyleVar v,float x,float y) {ImGui.PushStyleVar(v,new Vector2(x,y)*Scale);pushedVars++;}
        var t=colors;
        C(ImGuiCol.WindowBg,t.Base);C(ImGuiCol.ChildBg,t.Panel);C(ImGuiCol.PopupBg,t.Panel);
        C(ImGuiCol.Border,t.Edge);
        ImGui.PushStyleColor(ImGuiCol.Separator,Rgb(t.Edge) with {W=0.55f});pushedColors++;
        C(ImGuiCol.Text,t.Ink);C(ImGuiCol.TextDisabled,t.Muted);
        C(ImGuiCol.TitleBg,t.Field);C(ImGuiCol.TitleBgActive,t.Field);C(ImGuiCol.TitleBgCollapsed,t.Field);
        C(ImGuiCol.Button,t.Field);C(ImGuiCol.ButtonHovered,t.Active);C(ImGuiCol.ButtonActive,t.Active);
        C(ImGuiCol.FrameBg,t.Field);C(ImGuiCol.FrameBgHovered,t.Active);C(ImGuiCol.FrameBgActive,t.Active);
        C(ImGuiCol.Header,t.Field);C(ImGuiCol.HeaderHovered,t.Active);C(ImGuiCol.HeaderActive,t.Active);
        C(ImGuiCol.CheckMark,t.Accent);C(ImGuiCol.SliderGrab,t.Accent);C(ImGuiCol.PlotHistogram,t.Active);
        C(ImGuiCol.TableHeaderBg,t.Field);C(ImGuiCol.TableBorderStrong,t.Edge);
        C(ImGuiCol.TableRowBg,t.Panel);
        ImGui.PushStyleColor(ImGuiCol.TableRowBgAlt,Vector4.Lerp(Rgb(t.Panel),Rgb(t.Base),0.52f));pushedColors++;
        ImGui.PushStyleColor(ImGuiCol.TableBorderLight,Vector4.Lerp(Rgb(t.Panel),Rgb(t.Edge),0.30f));pushedColors++;
        C(ImGuiCol.TextSelectedBg,t.Active);
        C(ImGuiCol.ScrollbarBg,t.Base);C(ImGuiCol.ScrollbarGrab,t.Edge);C(ImGuiCol.ScrollbarGrabHovered,t.Accent);
        C(ImGuiCol.ScrollbarGrabActive,t.Active);C(ImGuiCol.ResizeGrip,t.Edge);C(ImGuiCol.ResizeGripHovered,t.Accent);
        F(ImGuiStyleVar.WindowRounding,12);F(ImGuiStyleVar.ChildRounding,6);F(ImGuiStyleVar.FrameRounding,4);
        F(ImGuiStyleVar.WindowBorderSize,1.5f);F(ImGuiStyleVar.FrameBorderSize,0);F(ImGuiStyleVar.ChildBorderSize,0);
        F(ImGuiStyleVar.ScrollbarSize,10);F(ImGuiStyleVar.PopupRounding,7);
        V(ImGuiStyleVar.CellPadding,5,3);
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
    private bool Primary(string title,bool arrow=false)
    {
        ImGui.PushStyleColor(ImGuiCol.Button,Aqua);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered,Vector4.Lerp(Aqua,Gold,0.22f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,Gold);
        ImGui.PushStyleColor(ImGuiCol.Text,Rgb(colors.Panel));
        bool pressed=arrow?ImGui.ArrowButton(title,ImGuiDir.Down):ImGui.Button(title);
        ImGui.PopStyleColor(4);return pressed;
    }
}
