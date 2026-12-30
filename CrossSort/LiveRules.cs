using Lumina.Excel.Sheets;
using System.Text.RegularExpressions;

namespace CrossSort;

// Source IDs are stable across plugin releases. These rules also run for IDs
// outside the bundled drop catalogue and for holes inside it.
internal sealed class LiveRules(Func<uint,ItemFood?> food,Func<IEnumerable<Recipe>> recipes,
    Func<IEnumerable<SpecialShop>> shops,Action<Exception>? warn=null)
{
    public static readonly string[] Names=["战斗料理与药品","生产采集补给","钓饵与普通水产","魔晶石与半魔晶石",
        "宝图与寻宝","部队工房与航行","特殊战场与古武","陆行鸟与栽培","典礼与纪念品","修理与通用道具"];
    public static readonly string[] Defaults=["C","C","C","B","D","B","A","D","D","B"];
    public static readonly (int Id,int Parent,string Name)[] Families=[
        (300,46,"战斗料理"),(301,46,"制作料理"),(302,46,"采集料理"),(303,44,"采集用药"),
        (304,33,"消耗型钓饵"),(305,33,"拟饵与钓具"),(306,33,"宇宙探索钓饵"),
        (307,82,"种子与幼苗"),(308,82,"土壤与肥料"),(309,82,"栽培辅料"),
        (310,61,"绝境战图腾"),(311,61,"讨伐战图腾"),(312,61,"零式断章与战斗记录"),
        (313,61,"普通团本兑换零件"),(314,61,"团本古钱"),(315,61,"惰性水晶与晶簇"),
        (316,61,"古币与换金品"),(317,61,"雇员培训与转职"),(318,61,"陆行鸟饲料"),
        (319,61,"金碟与优待券"),(320,63,"典礼请柬"),(321,63,"青魔法教材"),
        (322,63,"武器兑换神典石"),(323,63,"失传碎晶"),(324,63,"博兹雅物资"),
        (325,63,"新月岛物资"),(326,63,"部队工房委托"),(327,61,"发型样式"),(328,61,"演技教材"),
        (329,61,"面部配饰"),(330,61,"时尚配饰"),(331,61,"九宫幻卡卡包"),
        (332,61,"战果与冒险记录"),(333,61,"上锁的宝箱"),(334,61,"藏宝图"),
        (335,54,"灵砂与精选产物"),(336,54,"炼金用水"),(337,54,"药草与花材"),
        (338,48,"陶土与矿土"),(339,48,"矿物与化石"),(340,60,"驱幻用品"),
        (341,61,"老主顾交付品"),(342,61,"伊修加德重建制品"),(343,61,"采购与兑换票据"),
        (344,61,"房屋雇用契约"),(345,61,"部队与工房用品"),(346,61,"寻宝与地图道具"),
        (347,44,"战斗强化药"),(348,44,"特殊场景用药"),(349,54,"炼金强化素材"),
        (350,45,"烹饪用水与饮品"),(351,45,"食用油与酱料"),(352,63,"活动票券"),
        (353,61,"友好部族委托"),(354,61,"古武任务物品"),(355,61,"特殊战场道具"),
        (356,56,"装备改良部件"),(357,61,"传送优惠券"),(358,56,"工房船体骨架"),
        (359,-1,"图腾兑换装备（难度待核对）"),..RelicWeapons.Sources];

    // Share the generator's material/food/furniture rules with the live path.
    // Only run them for items missing from the bundled index, once per ID.
    private static class Shape
    {
        private static readonly ILookup<int,(int Id,Regex Test)> Patterns=Groups.Patterns.ToLookup(
            p=>p.Parent,p=>(p.Id,new Regex(p.Pattern,RegexOptions.CultureInvariant|RegexOptions.NonBacktracking)));
        public static int Match(int category,string name)
        {
            foreach(var pattern in Patterns[category])if(pattern.Test.IsMatch(name))return pattern.Id;
            return 0;
        }
    }
    private Dictionary<uint,int>? gearSources;
    private ExchangeCatalog exchanges=new();
    internal ExchangeCatalog Exchanges { get { ReadShops();return exchanges; } }
    private HashSet<uint>? products,culinary;
    private void ReadRecipes()
    {
        if(products!=null)return;
        products=[];culinary=[];
        try
        {
            foreach(var r in recipes())
            {
                if(r.ItemResult.RowId==0)continue;
                products.Add(r.ItemResult.RowId);
                if(r.CraftType.RowId!=7)continue;
                foreach(var i in r.Ingredient)if(i.RowId>0)culinary.Add(i.RowId);
            }
        }
        catch(Exception e){warn?.Invoke(e);}
    }

    private static bool UltimateToken(uint id,string name)=>id is 21197 or 23175 or 28633 or 36810 or 38951 or 44743 or 52321 ||
        name.EndsWith("图腾") && name.Contains("绝境");
    private static bool Savage(string name)=>name.StartsWith('第') && name.Contains('页') && name.EndsWith("断章") ||
        name.Contains("战斗记录之");
    private static bool NormalRaid(string name)=>name.Contains("全息投影") ||
        name.StartsWith("古旧的") || name.StartsWith("腐朽的") ||
        (name.StartsWith("戈耳狄") || name.StartsWith("弥达斯") || name.StartsWith("亚历山大") ||
         name.StartsWith("德尔塔") || name.StartsWith("西格玛") || name.StartsWith("阿尔法")) &&
        (name.EndsWith("透镜") || name.EndsWith("长杆") || name.EndsWith("弹簧") || name.EndsWith("螺栓") ||
         name.EndsWith("曲柄") || name.EndsWith("踏板") || name.EndsWith("锁链"));
    private void ReadShops()
    {
        if(gearSources==null)
        {
            gearSources=[];
            var offers=new ExchangeCatalog();
            try
            {
                foreach(var shop in shops())
                foreach(var row in shop.Item)
                {
                    if(row.ReceiveItems[0].Item.RowId==0)continue;
                    int source=0;
                    foreach(var c in row.ItemCosts)
                    {
                        if(c.CurrencyCost==0)continue;
                        uint currency=c.ItemCost.RowId;
                        if(c.CostType==2){source=207;break;}
                        if(c.CostType==3){if(currency is 2 or 4 or 6 or 7)source=210;continue;}
                        if(currency==0 || c.ItemCost.ValueNullable is not {} item)continue;
                        var n=item.Name.ToString();
                        bool savage=Savage(n);
                        if(savage || UltimateToken(currency,n))
                        {
                            source=savage?173:172;
                            offers.Add(shop.RowId,row,item);
                            break;
                        }
                        if(n.EndsWith("图腾"))
                        {
                            // Future ultimate tokens do not necessarily carry a
                            // difficulty in their name. Prefer the linked duty.
                            source=shop.RequiredContentFinderCondition.ValueNullable?.ContentType.RowId switch
                            {
                                28=>172,4=>177,_=>359
                            };
                        }
                        else if(item.ItemSortCategory.RowId==55 && NormalRaid(n))source=174;
                        else if(n.EndsWith("聚魔柄"))source=208;
                        else if(n is "狼印战绩" or "战利水晶")source=209;
                        else if(n is "兵团徽章" or "怪物狩猎的战利品" or "同盟徽章")source=211;
                        else if(n=="金碟币")source=213;
                    }
                    if(source==0)continue;
                    foreach(var result in row.ReceiveItems)
                        if(result.Item.RowId!=0 && (source is 172 or 173 or 174 || !gearSources.ContainsKey(result.Item.RowId)))
                            gearSources[result.Item.RowId]=source;
                }
                // Never expose a partial list of alternatives after a failed scan.
                exchanges=offers;
            }
            catch(Exception e){warn?.Invoke(e);}
        }
    }

    private int GearSource(uint id)
    {
        ReadShops();
        if(gearSources!.TryGetValue(id,out int known))return known;
        ReadRecipes();
        return products!.Contains(id)?179:0;
    }

    private int Buff(ItemAction action)
    {
        if(action.Action.RowId is not (844 or 845 or 846) || food(action.Data[1]) is not {} row)return 0;
        int type=0;
        foreach(var param in row.Params)
        {
            switch(param.BaseParam.RowId)
            {
                case 11 or 70 or 71:return 301;
                case 10 or 72 or 73:return 302;
                case >=1 and <=6 or 19 or 22 or 27 or 44 or 45 or 46:type=300;break;
            }
        }
        return type;
    }

    internal ItemFacts Read(Item row,byte[] index)
    {
        var id=row.RowId;
        var (nq,hq,sub,form)=ItemFacts.Lookup(index,id);
        int cat=(int)row.ItemUICategory.RowId, sort=(int)row.ItemSortCategory.RowId;
        var n=row.Name.ToString();
        bool equip=row.EquipSlotCategory.RowId!=0;
        bool indexed=(nq|hq|sub)!=0;
        if(!indexed && !equip)sub=Shape.Match(cat,n);
        var f=new ItemFacts(id,n,row.Icon,Math.Max(1,(int)row.StackSize),row.IsUnique,cat,row.LevelEquip,
            (int)row.LevelItem.RowId,equip,row.Rarity,row.IsUntradable,nq,hq,sub,sort,(int)row.ClassJobCategory.RowId,form);
        if(n.Length==0 || cat==0)return f;
        ItemFacts Set(int group,int family=0,string why="游戏分类与用途")=>f with
        {
            LiveGroup=group,Sub=family!=0?family:sub,Form=family!=0 && family!=sub && sub!=0?sub:form,
            Evidence=why
        };
        if(equip)
        {
            int relic=RelicWeapons.Identify(row,n);
            if(relic!=0)
                return f with {LiveGroup=2,Sub=relic,Evidence=RelicWeapons.Replica(relic)?
                    "国服肝武复制品系列":"国服武器说明与任务阶段编号"};
            if(indexed || row.ClassJobCategory.ValueNullable is not {} job || row.ClassJobCategory.RowId==0)return f;
            bool crafter=job.CRP||job.BSM||job.ARM||job.GSM||job.LTW||job.WVR||job.ALC||job.CUL||job.MIN||job.BTN||job.FSH;
            int group=job.ADV || crafter && (job.GLA||job.PLD||job.MRD||job.WHM)?4:crafter?3:2;
            int source=GearSource(id);
            return Set(group,source,source==179?"制作配方":source!=0?"游戏兑换表":"按可装备职业归类，来源待核对") with {Review=source is 0 or 359};
        }
        var action=row.ItemAction.Value;
        uint use=action.Action.RowId;
        if(cat==46 || cat==44)
        {
            int buff=Buff(action);
            if(cat==46)return Set(buff is 301 or 302?18:17,buff,buff==0?"食品类别":"食用效果");
            if(buff==301)return Set(18,55,"药品效果");
            if(buff==302)return Set(18,303,"药品效果");
            int medicine=use switch {847=>43,848=>44,849=>45,1053=>46,842=>47,841=>48,846=>347,8667=>348,_=>0};
            return Set(17,sub is >0 and <220?sub:medicine,"药品效果与用途");
        }
        if(cat==33)
        {
            bool lure=n.Contains("拟饵") || n.Contains("诱饵") || n.EndsWith("钓钩") || n.EndsWith("铁板钩") ||
                n.EndsWith("亮片") || n.Contains("勺形") || n.EndsWith("肉笼") || n=="弓角";
            return Set(19,sort==0?306:lure?305:304);
        }
        if(cat==47)
        {
            if(sort==14)return Set(15,row.Description.ToString().Contains("之皇")?182:181,"水产排序与物品说明");
            if(sort==15)return Set(16,row.Rarity==3?184:183);
            if(sort==0)return Set(13,186);
            if(sort is 13 or 16)
            {
                if(sub==185)return f;
                if(!indexed){ReadRecipes();if(culinary!.Contains(id))return Set(6,185,"烹调师配方");}
                return Set(19);
            }
        }
        if(cat is 58 or 83)return Set(20);
        if(cat is >=90 and <=93 or >=101 and <=104)return Set(22);
        if(cat==82)return Set(24,n.Contains("土") || n.Contains("肥")?308:
            n.Contains("种") || n.Contains("幼苗") || n.Contains("球根") || n.Contains("球茎")?307:309);
        if(cat==60)return sort==42?Set(23,152):n.Contains("暗物质")?Set(26,150):Set(7,n.Contains("驱幻")?340:151);
        if(cat==56)return sort switch {18=>Set(16,190),42=>Set(23,191),53=>Set(22,358),55=>Set(12,356),_=>Set(16)};
        if(cat is >=47 and <=54)
        {
            int special=sort switch {18=>190,42=>191,43=>192,44=>193,53=>194,55=>195,38=>196,64=>197,
                39 or 40 or 65=>198,77 or 79 or 81=>199,>=31 and <=36 or 69 or 72 or 78 or 80 or 83 or 91=>200,
                19=>201,28 or 29 or 75 or 85=>202,74=>203,87 or 88 or 89=>204,_=>0};
            if(special!=0)return Set(special is >=196 and <=202?13:16,special);
            if(cat==48)
            {
                if(n.Contains("磨刀石")||n.Contains("研磨剂"))return Set(11,205);
                if(n.Contains("土") && (sub is 0 or 10))return Set(11,338);
                if(n.Contains("化石") || n.Contains("陨石") || n.Contains("云母"))return Set(11,339);
                if((nq|hq)==0)return n.EndsWith("原石")?Set(10,6):n.Contains("矿")?Set(1,5):
                    n.Contains("石英")||n.Contains("晶")?Set(10,8):n.Contains("宝石")||n.Contains("玛瑙")||n.Contains("珍珠")?Set(10,7):
                    Set(11,sub==0?9:sub);
            }
            if(cat==54)
            {
                if(n.EndsWith("灵砂"))return Set(6,335);
                if(n.EndsWith("泉水") || n.EndsWith("天然水") || n.EndsWith("清水"))return Set(6,336);
                if(n.EndsWith("草") || n.EndsWith("花") || n.EndsWith("花瓣"))return Set(6,337);
                if(n.Contains("幻水") || n.EndsWith("炼金溶剂"))return Set(6,349);
            }
        }
        if(cat==45)
        {
            if(n.EndsWith("泉水") || n.EndsWith("饮料"))return Set(6,350);
            if(n.EndsWith("酱") || n.EndsWith("食用油") || n.EndsWith("橄榄油"))return Set(6,351);
        }
        if(cat==61)
        {
            if(use is 4647 or 29153)return Set(12,Groups.GearBoxSub,"物品开箱动作");
            if(use==2633)return Set(7,n.StartsWith("发型")?327:328);
            if(use is 20086 or 37312)return Set(7,use==37312?329:330);
            if(use is 29459 or 25174)return Set(9,use==29459?12:15);
            if(use is 2120 or 19743 or 43141 or 43142)return Set(9,n.Contains("幻卡")?331:332);
            if(sort==60)return Set(21,334);
            if(n.Contains("藏宝图") || n.Contains("宝物地图"))return Set(21,346);
            if(n.Contains("上锁") && n.Contains('箱'))return Set(21,333);
            if(n.Contains("传送网") && n.Contains('券'))return Set(14,357);
            if(sort==58 || n.Contains("雇员") && (n.Contains("录") || n.Contains("心得")))return Set(26,317);
            if(sort==51)return Set(24,318);
            if(sort==52)return Set(24,28);
            if(sort==50)return n.Contains("转轮")?Set(22,345):Set(8,344);
            if(sort==53)return Set(22,345);
            if(sort==54)return Set(26,316);
            if(sort==57 || n.Contains("金碟优待"))return Set(25,319);
            if(sort==18)return Set(16,190);
            if(sort is 42 or 43)return Set(23,354);
            if(sort is 44 or 48 or 86 or 89)return Set(23,355);
            if(sort is >=31 and <=36 or 69 or 72 or 78 or 80 or 83 or 91)return Set(13,341);
            if(sort is 28 or 29 or 75 or 85)return Set(13,353);
            if(sort is 38 or 64)return Set(13,342);
            if(sort is 37 or 67 or 71 or 82 || n.StartsWith("收藏用") || n.StartsWith("面向收藏家"))return Set(13,20);
            if(sort is 39 or 40 or 65 or 70 or 77 or 79 or 81)return Set(13,21);
            if(UltimateToken(id,n))return Set(12,310);
            if(Savage(n))return Set(12,312);
            if(n.EndsWith("图腾"))return Set(12,311);
            if(n.EndsWith("古钱"))return Set(12,314);
            if(n.StartsWith("惰性") && (n.Contains("水晶") || n.Contains("晶簇")))return Set(20,315);
            if(sort==55 && NormalRaid(n))return Set(12,313);
            if(n.Contains("票据") || n.EndsWith("兑换券"))return Set(12,343);
            if(sort==55)return Set(12,22);
            if(n.Contains("纪念") || n.Contains("请柬"))return Set(25,18);
            if(n.Contains("魔法棱晶") || n.Contains("烟花"))return Set(9,18);
            if(!indexed){ReadRecipes();if(culinary!.Contains(id))return Set(6,24,"烹调师配方");}
        }
        if(cat==63)
        {
            if(n.Contains("请柬"))return Set(25,320);
            if(n.StartsWith("天青图腾"))return Set(9,321);
            if(n.EndsWith("神典石") && sort!=3)return Set(12,322);
            if(n.Contains("失传碎晶"))return Set(23,323);
            if(sort==48)return Set(23,324);
            if(sort==86)return Set(23,325);
            if(sort==44)return Set(23,34);
            if(sort is 42 or 43)return Set(23,36);
            if(sort==24)return Set(22,326);
            if(sort==53)return Set(22,33);
            if(sort==52 || use==1013)return Set(24,use==1013?27:28);
            if(use is 1322 or 2136 or 4107)return Set(9,use==1322?26:use==2136?29:30);
            if(use==816)return Set(14,32);
            if(n.Contains("传送券") || n.Contains("传送网使用券") || n.EndsWith("详细地图"))return Set(14,31);
            if(sort==8)return Set(25,352);
            if(sort==55)return Set(12,35);
            if(sort is 28 or 29 or 75 or 85)return Set(13,41);
        }
        if((nq|hq)!=0)return f;
        // Never infer a destination just from colour or level. Virtual storage,
        // currencies and unknown categories stay unassigned.
        int fallback=cat switch {45 or 54=>6,47=>19,49=>1,50 or 51 or 52 or 53=>5,55=>7,
            57 or >=64 and <=80 or 95=>8,81 or 85 or 86 or 94=>9,_=>0};
        return Set(fallback,0,fallback==0?"未识别用途 · 自动分配":sub==0?"游戏原生类别":"游戏原生类别与名称") with
            {Review=fallback==0 && cat is not (39 or 59 or 100 or 112) && !(cat==63 && sort is 0 or 3)};
    }
}
