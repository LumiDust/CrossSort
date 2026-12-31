using CrossSort;

internal static class WorkspaceTests
{
    internal static void Run(Action<bool,string> test)
    {
        {
            var ring=new CrossSort.Stack(34816,false,1,1,1);
            CrossSort.Stack?[] bag=new CrossSort.Stack?[140],goal=new CrossSort.Stack?[140];
            bag[8]=goal[22]=ring;
            Store[] scope=[new("bag","背包",bag,default),new("A","示例雇员",[ring with{Hq=true}],default)];
            var preview=new Plan(new(){{"bag",goal},{"A",scope[1].Slots}},[]);
            PreviewMovement[] Rows()=>PreviewMovement.Compare(34816,false,scope,preview).ToArray();
            test(Rows().Single().Describe()=="留在背包 · 仅换位   第 1 页 9 格 → 第 1 页 23 格",
                "Preview movement shows actual ring slot change without implying retainer transfer");
            preview.Result["bag"]=bag;
            test(Rows().Single().Describe().Contains("原位保留"),"Preview movement distinguishes untouched stack");
            preview.Result["bag"]=[null];preview.Result["A"]=[scope[1].Slots[0],ring];
            test(Rows().Select(r=>r.Delta).SequenceEqual(new[]{-1,1}) &&
                Rows()[1].Describe().StartsWith("示例雇员 · 转入 1 个"),"Preview movement separates cross-store deltas by quality");
            var mat=ring with{Limit=99};
            scope[0]=new("bag","背包",[mat,mat],default);
            preview.Result["bag"]=[mat with{Count=2},null];preview.Result.Remove("A");
            test(Rows().Single().Describe().Contains("合堆"),"Preview movement distinguishes internal merges and skips excluded stores");
        }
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
            int fullScope=WorkspaceLayout.Columns(body,12,146,6);
            test(fullScope is >=1 and <=6 && (body-7*(fullScope-1))/fullScope>=146 && 12%fullScope==0,
                $"UI layout {width} ten retainers plus bag and saddlebag fill balanced rows");
            test(stores==(width<=886?3:6) && (body-7*(stores-1))/stores>=132,
                $"UI layout {width} store buttons fit without a single orphan");
            test(board==(width<=886?2:4) && (body-7*(board-1))/board>=210,
                $"UI layout {width} retainer cards");
            float available=height-60;
            test(WorkspaceLayout.NavigationRow(available)*11+135<=available,
                $"UI layout {width} all eleven navigation rows including company actions");
            var company=WorkspaceLayout.Company(body,available-100);
            test(company.Stacked==(width<=886) && (company.Stacked ||
                company.Width>=430 && body-company.Width-7>=385 &&
                company.Height==company.Detail && company.Height<=available-100),
                $"UI layout {width} company search, settings and action bar");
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
        test(WorkspaceLayout.SlotLabel("bird",140,69)=="普通 2 · 第 35 格" &&
             WorkspaceLayout.SlotLabel("bird",140,70)=="扩展 1 · 第 1 格" &&
             WorkspaceLayout.SlotLabel("bird",140,139)=="扩展 2 · 第 35 格" &&
             WorkspaceLayout.SlotLabel("bird",70,69)=="第 2 页 35 格" &&
             WorkspaceLayout.SlotLabel("bag",140,139)=="第 4 页 35 格" &&
             WorkspaceLayout.SlotLabel("10",175,174)=="第 5 页 35 格",
             "UI lookup and preview use the same tab labels through the last slot");
        var fromExtra=new Transfer(new("bird",139),new("bag",70),new(4552,false,1,999,6),null);
        var toMain=new Transfer(new("bag",70),new("bird",69),fromExtra.Item,null);
        test(fromExtra.Describe(_=>"药水",k=>k).Contains("bird 扩展 2 · 第 35 格 → bag 第 3 页 1 格") &&
             toMain.Describe(_=>"药水",k=>k,140).Contains("bird 普通 2 · 第 35 格") &&
             toMain.Describe(_=>"药水",k=>k,70).Contains("bird 第 2 页 35 格"),
             "Transfer diagnostics agree with preview for both tabs and the normal saddlebag");
    }
}
