using Lumina.Excel.Sheets;

namespace CrossSort;

// A battle relic and its cosmetic replica are separate sources. Stable subtype
// IDs are stored in exported rules. Never infer a relic from its colour alone.
internal static class RelicWeapons
{
    internal const string Originals="relic", Replicas="relicCopies";
    internal const int OriginalGroup=157, ReplicaGroup=158;
    internal static readonly (int Id,string Label)[] Series=[
        (360,"古武 · 黄道武器（上古武器）"),
        (361,"魂武 · 元灵武器"),
        (362,"优武 · 禁地兵装（优雷卡）"),
        (363,"义军武器（义武）"),
        (364,"曼德维尔武器（曼武）"),
        (365,"幻境武器（幻武）")];
    internal const int CopyOffset=6;
    internal static IEnumerable<(int Id,int Parent,string Name)> Sources=>
        Series.Select(s=>(s.Id,-3,s.Label)).Concat(Series.Select(s=>(s.Id+CopyOffset,-4,s.Label+" · 复制品")));
    internal static bool Original(int sub)=>sub is >=360 and <=365;
    internal static bool Replica(int sub)=>sub is >=366 and <=371;
    internal static string? Branch(int sub)=>Original(sub)?Originals:Replica(sub)?Replicas:null;
    private static readonly Dictionary<int,string> SearchTerms=Sources.ToDictionary(x=>x.Id,x=>
        (Original(x.Id)?"肝武本体 ":"肝武复制品 ")+x.Name);
    internal static bool Search(int sub,string text)=>sub!=0 && SearchTerms.TryGetValue(sub,out var terms) &&
        terms.Contains(text,StringComparison.OrdinalIgnoreCase);

    internal static int Identify(Item row,string name)
    {
        if(row.EquipSlotCategory.RowId==0 || !Groups.Weapons.Contains((int)row.ItemUICategory.RowId))return 0;
        uint id=row.RowId;
        // Optional kettle knuckles share the Zodiac description but aren't a weapon upgrade.
        if(id is >=14884 and <=14886)return 0;
        // The CN Item sheet calls most replicas simply "复制品". These are
        // the actual replica batches, not every replica at that level.
        if(name.EndsWith("（复制品）",StringComparison.Ordinal))
        {
            if(row.LevelItem.RowId!=1)return 0;
            return id switch
            {
                >=12116 and <=12213=>366,
                >=13776 and <=13789 or >=15115 and <=15128 or >=15893 and <=15906
                    or >=16912 and <=16925 or >=16972 and <=16999 or >=20998 and <=21011=>367,
                >=23126 and <=23141 or >=24125 and <=24140 or >=24832 and <=24847 or >=28307 and <=28338=>368,
                >=31631 and <=31648 or >=32687 and <=32722 or >=33715 and <=33750 or >=33820 and <=33837=>369,
                _ when row.LevelEquip==90 && name.StartsWith("曼德维尔",StringComparison.Ordinal)=>370,
                _ when row.LevelEquip==100 && (name.StartsWith("幻境",StringComparison.Ordinal) ||
                    name.StartsWith("哑光幻境",StringComparison.Ordinal))=>371,
                _=>0
            };
        }
        // Missing descriptions include unfinished ARR relics, the two blue
        // Anima steps, the weathered Eureka base and two quest starters.
        string description=row.Description.ToString();
        return row.LevelEquip switch
        {
            50 when id is 1665 or 1735 or 1805 or 1874 or 1944 or 2046 or 2135 or 2191 or 2192 or 7887 ||
                description.Contains("上古武器") || description.Contains("黄道勇士") || description.Contains("黄道武器")=>360,
            60 when id is >=13597 and <=13624 || description.Contains("元灵武器")=>361,
            70 when id is >=17817 and <=17832 || description.Contains("禁地兵装")=>362,
            80 when id is >=30228 and <=30245 || description.Contains("义军武器")=>363,
            90 when id is >=38400 and <=38419 || description.Contains("曼德维尔武器")=>364,
            100 when description.Contains("幻境武器")=>365,
            _=>0
        };
    }
}
