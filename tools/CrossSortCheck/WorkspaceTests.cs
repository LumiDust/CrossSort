using CrossSort;

internal static class WorkspaceTests
{
    internal static void Run(Action<bool,string> test)
    {
        foreach(bool defaultQuick in new[]{true,false})
        {
            var mode=new SortChoice();
            test(mode.Current(defaultQuick)==defaultQuick && !mode.TakeReview(),
                 $"shared sort split button uses saved character mode {defaultQuick}");
            mode.Select(!defaultQuick,defaultQuick);
            test(mode.Current(defaultQuick)!=defaultQuick && !mode.ReviewPending,
                 $"shared sort switch only changes preview {defaultQuick}");
            mode.RequestReview();
            test(mode.ReviewPending && mode.TakeReview() && !mode.TakeReview() && mode.Current(defaultQuick)!=defaultQuick,
                 $"shared sort opens confirmation once after inventory read {defaultQuick}");
            mode.Reset();
            test(mode.Current(defaultQuick)==defaultQuick && !mode.ReviewPending,
                 $"shared sort restores default after one run {defaultQuick}");
            mode.RequestReview();mode.Select(!defaultQuick,defaultQuick);
            test(!mode.TakeReview(),"shared sort does not review a stale mode");
        }
        foreach(var (width,height) in new[]{(800,520),(886,580),(1080,625),(1140,716),(1440,900),(1920,1080)})
        {
            float inner=width-26;
            float body=inner-WorkspaceLayout.Sidebar(inner)-12-16;
            var prefs=WorkspaceLayout.Preference(body);
            test(!prefs.Stacked && prefs.Label>=290 && prefs.Control>=244 &&
                Math.Abs(prefs.Label+prefs.Control+24-body)<0.01f,$"UI layout {width} settings label and control");
            int stores=WorkspaceLayout.Columns(body,6,132,8);
            int board=WorkspaceLayout.Columns(body,4,210,8);
            test(stores==(width<=886?3:6) && (body-7*(stores-1))/stores>=132,
                $"UI layout {width} store buttons fit without a single orphan");
            test(board==(width<=886?2:4) && (body-7*(board-1))/board>=210,
                $"UI layout {width} retainer cards");
            float available=height-60;
            test(WorkspaceLayout.NavigationRow(available)*10+135<=available,
                $"UI layout {width} all ten navigation rows");
            var gear=WorkspaceLayout.Split(body,available-100,304,525,461,0.39f);
            test(gear.Stacked==(width<=886) && (gear.Stacked?
                gear.Width==body && gear.Height>=206 && gear.Detail>=240:
                gear.Width>=304 && body-gear.Width-7>=461 && gear.Detail==gear.Height),
                $"UI layout {width} equipment list and detail");
            var rules=WorkspaceLayout.Split(body,available-100,252,298,500,0.23f);
            float room=rules.Stacked?body:body-rules.Width-7;
            test(WorkspaceLayout.SideBySideRules(room)==(width==1920) && room>=500,
                $"UI layout {width} classification editor and item preview");
            var gridHeight=Math.Max(310,height-235);
            float cell=WorkspaceLayout.Cell(body,gridHeight);
            test(WorkspaceLayout.StackInspector(body)==(width==800) &&
                body-2*(5*cell+42)-7>=(width==800?0:267) && cell*7+83<=gridHeight+0.01,
                $"UI layout {width} two full inventory grids and inspector");
        }
        test(WorkspaceLayout.Preference(557).Stacked && !WorkspaceLayout.Preference(558).Stacked,
            "UI layout preferences wrap at minimum label width");
        test(WorkspaceLayout.CapacityLabel(55,55,140)=="55 / 140" &&
            WorkspaceLayout.CapacityLabel(55,42,140)=="55 → 42 / 140" &&
            WorkspaceLayout.CapacityLabel(55,null,140)=="未参与" &&
            WorkspaceLayout.CapacityLabel(55,0,140)=="55 → 0 / 140","UI layout warehouse change and empty states");
        test(WorkspaceLayout.Fits(107,100,7) && !WorkspaceLayout.Fits(106,100,7),
            "UI layout control wraps exactly below available width");
        test(WorkspaceLayout.Split(772,440,304,525,461,0.39f).Stacked==false &&
             WorkspaceLayout.Split(771,440,304,525,461,0.39f).Stacked,
            "UI layout resize across equipment breakpoint");
        test(WorkspaceLayout.Columns(890,0,210,4)==1 && WorkspaceLayout.Columns(890,9,132,8)==5,
            "UI layout no retainers and extra retainers");
    }
}
