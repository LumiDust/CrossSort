using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly CompanySearch blacklistSearch=new(),legacyDeliverySearch=new();
    private readonly CompanySearch exchangeSearch=new(),legacyExchangeSearch=new();
    private IReadOnlyList<CompanySearchRow>? companyGear;
    private IReadOnlyList<CompanyOffer>? searchedOffers;
    private IReadOnlyList<CompanySearchRow> companyProducts=[];

    private IReadOnlyList<CompanySearchRow> CompanyGearCatalog()
    {
        if(companyGear!=null)return companyGear;
        List<CompanySearchRow> rows=[];
        foreach(var item in data.GetExcelSheet<Item>())
        {
            if(item.RowId is 0 or >999999 || item.EquipSlotCategory.RowId==0 || item.Name.IsEmpty)continue;
            var name=item.Name.ToString();
            if(!string.IsNullOrWhiteSpace(name))
                rows.Add(new(item.RowId,name,(int)item.LevelItem.RowId));
        }
        rows.Sort(static (a,b)=>a.Value==b.Value?a.Id.CompareTo(b.Id):b.Value.CompareTo(a.Value));
        return companyGear=rows;
    }

    private IReadOnlyList<CompanySearchRow> CompanyProductCatalog()
    {
        var offers=CurrentCompanyOffers();
        if(!ReferenceEquals(searchedOffers,offers))
        {
            companyProducts=offers.Select(static o=>new CompanySearchRow(o.Id,o.Name,o.Price)).ToArray();
            searchedOffers=offers;
        }
        return companyProducts;
    }

    private static CompanySearchRow? SelectedProduct(IReadOnlyList<CompanySearchRow> offers,uint id)
    {
        for(int i=0;i<offers.Count;i++)
            if(offers[i].Id==id)return offers[i];
        return null;
    }

    private bool DrawCompanyProduct(ref int product,bool legacy=false)
    {
        var offers=CompanyProductCatalog();
        bool edited=false;
        if(!legacy)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Gold,"兑换物品");
        }
        if(product>0)
        {
            ImGui.PushTextWrapPos(0);
            if(SelectedProduct(offers,(uint)product) is {} current)
                ImGui.TextColored(Aqua,$"已选  {current.Name}  ·  {current.Value:N0} 军票 / 件");
            else ImGui.TextColored(Amber,$"已选  {Name((uint)product)}  ·  当前无法兑换");
            ImGui.PopTextWrapPos();
            Flow("清空选择");
            if(ImGui.SmallButton("清空选择")){product=0;edited=true;}
        }
        else ImGui.TextDisabled("尚未选择商品");
        if(offers.Count==0)
        {
            ImGui.TextWrapped("未找到可兑换商品，请检查所属军团和军衔。");
            return edited;
        }
        if(product!=CompanyExchangeRules.Venture &&
           SelectedProduct(offers,CompanyExchangeRules.Venture) is {} venture)
        {
            string label=$"选用{venture.Name} · {venture.Value:N0} 军票";
            Flow(label);
            if(ImGui.SmallButton(label))
            {
                product=(int)venture.Id;
                edited=true;
            }
        }
        ImGui.Spacing();
        var choice=DrawCompanySearch(legacy?legacyExchangeSearch:exchangeSearch,offers,product);
        if(choice==0)return edited;
        product=choice;
        return true;
    }

    // 老版交装只选中候选，由原白名单或排除清单按钮决定操作。新版仅允许加入黑名单。
    private int DrawCompanySearch(CompanySearch search,IReadOnlyList<CompanySearchRow>? offers,
        int selected,HashSet<uint>? blacklist=null)
    {
        string hint=offers!=null?"商品名、拼音或首字母":"装备名、拼音或首字母";
        float clear=ImGui.CalcTextSize("清除").X+2*ImGui.GetStyle().FramePadding.X+ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(search.Query.Length==0?-1:-clear);
        ImGui.InputTextWithHint("##companySearch",hint,ref search.Query,64);
        if(search.Query.Length>0)
        {
            Flow("清除");
            if(Button("清除"))search.Query="";
        }
        if(offers==null && string.IsNullOrWhiteSpace(search.Query))return 0;
        if(!search.Update(offers??CompanyGearCatalog()))
        {
            ImGui.TextDisabled("正在准备拼音搜索…");
            return 0;
        }
        var rows=search.Results;
        if(rows.Count==0)
        {
            ImGui.TextDisabled(offers!=null?"没有匹配的商品":"没有匹配的装备");
            return 0;
        }
        bool products=offers!=null;
        string title=products?"商品名称":"装备名称";
        string action=blacklist==null?"选择":"加入黑名单";
        int choice=0;
        if(!BeginCompanyLedger("##companyMatches",title,products,action,Math.Min(products?9:5,rows.Count)))return 0;
        try
        {
            if(search.ResetScroll){ImGui.SetScrollY(0);search.ResetScroll=false;}
            CompanyRows(rows.Count,i=>
            {
                var row=rows[i];
                bool listed=blacklist?.Contains(row.Id)??selected==row.Id;
                CompanyColumns(row.Name,row.Value,listed);
                if(listed)ImGui.TextDisabled(blacklist==null?"已选":"已在黑名单");
                else if(ImGui.SmallButton($"{action}##pick{row.Id}"))choice=(int)row.Id;
            });
        }
        finally{ImGui.EndTable();}
        return choice;
    }

    private bool CompanyBlacklistRows(HashSet<uint> list)
    {
        if(!BeginCompanyLedger("##companyBlacklist","黑名单装备",false,"移出黑名单",Math.Min(6,list.Count)))return false;
        uint? remove=null;
        try
        {
            var ids=list.Order().ToArray();
            var items=data.GetExcelSheet<Item>();
            CompanyRows(ids.Length,i=>
            {
                uint id=ids[i];
                int level=(int)(items.GetRowOrDefault(id)?.LevelItem.RowId??0);
                CompanyColumns(Name(id),level,false);
                if(ImGui.SmallButton($"移出黑名单##remove{id}"))remove=id;
            });
        }
        finally{ImGui.EndTable();}
        return remove is {} target && list.Remove(target);
    }

    private static float CompanyRowHeight=>ImGui.GetTextLineHeight()+2*ImGui.GetStyle().CellPadding.Y;

    private static bool BeginCompanyLedger(string key,string title,bool products,string action,int visibleRows)
    {
        if(!ImGui.BeginTable(key,3,ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerH,
            new(0,(visibleRows+1)*CompanyRowHeight+1)))return false;
        string number=products?"单价（军票）":"品级";
        float valueWidth=Math.Max(ImGui.CalcTextSize(number).X,ImGui.CalcTextSize(products?"100,000":"9999").X);
        float buttonWidth=ImGui.CalcTextSize(action).X+2*ImGui.GetStyle().FramePadding.X;
        ImGui.TableSetupColumn(title,ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn(number,ImGuiTableColumnFlags.WidthFixed,valueWidth+2);
        ImGui.TableSetupColumn("操作",ImGuiTableColumnFlags.WidthFixed,buttonWidth+2);
        ImGui.TableSetupScrollFreeze(0,1);
        LedgerHeaders(3,1);
        return true;
    }

    private static void CompanyRows(int count,Action<int> draw)
    {
        var clipper=ImGui.ImGuiListClipper();
        try
        {
            clipper.Begin(count,CompanyRowHeight);
            while(clipper.Step())
                for(int i=clipper.DisplayStart;i<clipper.DisplayEnd;i++)draw(i);
        }
        finally{clipper.Destroy();}
    }

    private void CompanyColumns(string name,int value,bool selected)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        float width=ImGui.GetContentRegionAvail().X;
        if(selected)Hint(name);else Text(name);
        if(ImGui.IsItemHovered() && ImGui.CalcTextSize(name).X>width)ImGui.SetTooltip(name);
        ImGui.TableNextColumn();
        NumericCell(value>0?value.ToString("N0"):"—");
        ImGui.TableNextColumn();
    }
}
