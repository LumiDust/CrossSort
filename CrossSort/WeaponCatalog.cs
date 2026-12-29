using Lumina.Excel.Sheets;

namespace CrossSort;

internal sealed record WeaponEntry(uint Id,string Family,string Series,string Job,string Stage,bool Replica,int Rank);

// The item sheet describes eligibility. Ownership, character progress and storage
// locations are deliberately independent of this catalogue.
internal static class WeaponCatalog
{
    internal static WeaponEntry? Identify(Item row,ItemFacts facts)
    {
        if(!facts.Equippable || facts.Id!=row.RowId || facts.Name.Length==0)return null;
        if(!facts.Weapon)
            return facts.Category is >=12 and <=32 && row.EquipSlotCategory.RowId==1
                ? Tool(row,facts) : null;

        if(RelicWeapons.Original(facts.Sub) || RelicWeapons.Replica(facts.Sub))return Relic(row,facts);
        // Only the source classification determines eligibility. Several ultimate
        // and savage weapons share an item level, including the latest tier.
        if(!facts.Ultimate && facts.Sub!=173)return null;
        var family=facts.Ultimate?"绝武":"零式武器";
        var series=(facts.Ultimate?Ultimate:Savage).GetValueOrDefault(facts.ItemLevel)??$"{family} · 装等 {facts.ItemLevel}";
        return new(facts.Id,family,series,Job(row),$"装等 {facts.ItemLevel}",false,1);
    }

    private static string Job(Item row)
    {
        // CN lists the base class before the job, e.g. 剑术师 骑士.
        var label=row.ClassJobCategory.ValueNullable?.Name.ToString().Trim()??"";
        return label.Length==0?"未知职业":label[(label.LastIndexOf(' ')+1)..];
    }

    private static readonly Dictionary<int,string> Ultimate=new()
    {
        [345]="巴哈姆特绝境战",[375]="究极神兵绝境战",[475]="亚历山大绝境战",
        [605]="幻想龙诗绝境战",[635]="欧米茄绝境验证战",[735]="光暗未来绝境战",[795]="妖星乱舞绝境战"
    };
    private static readonly Dictionary<int,string> Savage=new()
    {
        [210]="亚历山大 · 启动之章",[245]="亚历山大 · 律动之章",[275]="亚历山大 · 天动之章",
        [345]="欧米茄 · 德尔塔幻境",[375]="欧米茄 · 西格玛幻境",[405]="欧米茄 · 阿尔法幻境",
        [475]="伊甸 · 觉醒之章",[505]="伊甸 · 共鸣之章",[535]="伊甸 · 再生之章",
        [605]="万魔殿 · 边境之狱",[635]="万魔殿 · 炼净之狱",[665]="万魔殿 · 荒天之狱",
        [735]="阿卡狄亚 · 轻量级",[765]="阿卡狄亚 · 中量级",[795]="阿卡狄亚 · 重量级"
    };

    // Replica and matte columns hold the first Item ID of each cosmetic batch.
    // Copies are all item level 1. Only three pairs of originals need a suffix
    // to distinguish two upgrades of the same item level.
    private readonly record struct Step(int Level,string Name,uint Copy=0,uint Matte=0,string Suffix="");
    private static readonly Dictionary<int,(int Width,Step[] Steps)> Upgrades=new()
    {
        [360]=(0,[
            new(50,"半成品"),new(80,"上古武器"),new(90,"天极"),
            new(100,"魂晶",Suffix:"·魂晶"),new(100,"魂灵",Suffix:"·魂灵"),
            new(110,"新星"),new(115,"镇魂"),new(125,"黄道武器"),new(135,"本我")]),
        [361]=(14,[
            new(170,"元灵"),new(200,"觉醒",13776),new(210,"元灵武器",15115),new(230,"超导",15893),
            new(240,"百炼成钢",16912),new(260,"灵慧",16972),new(270,"真元灵武器",16986),new(275,"灵光",20998)]),
        [362]=(16,[
            new(290,"旧化"),new(335,"禁地兵装"),new(340,"禁地兵装+1"),new(345,"禁地兵装+2"),
            new(355,"常风",23126),new(360,"恒冰"),new(365,"恒冰+1"),new(370,"元素",24125),
            new(375,"元素+1"),new(380,"元素+2"),new(385,"涌火",24832),new(390,"丰水"),
            new(395,"丰水+1"),new(400,"新禁地兵装",28307),new(405,"优雷卡",28323,Suffix:"·优雷卡"),
            new(405,"改装",Suffix:"·改")]),
        [363]=(18,[
            new(485,"义军武器",31631),new(500,"改良型"),new(500,"回忆",32687,Suffix:"·回忆"),
            new(510,"裁决",32705),new(515,"改良型裁决",33715),new(535,"女王",33820,33733)]),
        [364]=(20,[
            new(615,"曼德维尔",39329),new(630,"惊异",40323),new(645,"威严",40952,40972),new(665,"盈满",40992)]),
        [365]=(22,[
            new(745,"半影",49099),new(760,"本影",50060),new(775,"黯影",51044,51022),
            new(790,"蚀影",51066),new(795,"秘影",51088)])
    };

    private static WeaponEntry Relic(Item row,ItemFacts facts)
    {
        bool replica=RelicWeapons.Replica(facts.Sub);
        int sub=replica?facts.Sub-RelicWeapons.CopyOffset:facts.Sub;
        var series=RelicWeapons.Series.First(s=>s.Id==sub).Label;
        var (width,steps)=Upgrades[sub];
        int index=-1;
        if(replica && sub==360)
        {
            // Zodiac copies are ordered by weapon, not by stage. The eight
            // shields at the end have no unfinished counterpart.
            index=(int)(facts.Id-12116+(facts.Category==11?1:0))%9;
        }
        else
        {
            // Prefer the suffix-specific step over the generic i500 upgrade.
            for(int i=steps.Length-1;i>=0;i--)
            {
                var step=steps[i];
                if(replica ? Batch(facts.Id,step.Copy,width) || Batch(facts.Id,step.Matte,width)
                    : facts.ItemLevel==step.Level && facts.Name.EndsWith(step.Suffix,StringComparison.Ordinal))
                {
                    index=i;
                    break;
                }
            }
        }
        // Rank zero keeps an unrecognized stage out of the highest known tier.
        return new(facts.Id,"战斗肝武",series,Job(row),index<0?"阶段待核对":steps[index].Name,replica,index+1);
    }

    private static bool Batch(uint id,uint first,int count)=>first!=0 && id>=first && id-first<count;

    // One batch contains all eight crafting and three gathering main hands.
    // The cosmic prototypes begin at level 10 and some early tools are white.
    private static readonly (string Series,uint[] Originals,(uint First,int Rank)[] Copies)[] Tools=
    [
        ("天钢工具",[29612,29623,29634,30282,30293,31714],[(30304,3),(31725,5),(36795,6)]),
        ("莫雯卓越工具",[38715,38726,38737,39732,39743,41180,41191],
            [(39754,3),(41202,4),(41213,5),(41224,6),(41235,7)]),
        ("宇宙工具",[45591,45602,45613,45624,45635,45646,45657,45668,45679,49009,
            49020,49031,49042,49053,49126,49137,49148,51756,51767,51778],
            [(49088,9),(49159,14),(51789,17),(51800,20)])
    ];

    private static WeaponEntry? Tool(Item row,ItemFacts facts)
    {
        bool replica=facts.ItemLevel==1 && facts.Name.EndsWith("（复制品）",StringComparison.Ordinal);
        foreach(var (series,originals,copies) in Tools)
        {
            int rank=replica?copies.FirstOrDefault(c=>Batch(facts.Id,c.First,11)).Rank:
                Array.FindIndex(originals,id=>Batch(facts.Id,id,11))+1;
            if(rank==0)continue;
            string stage=rank==originals.Length?"最终阶段":$"第{rank}阶段";
            return new(facts.Id,"生产采集",series,Job(row),stage,replica,rank);
        }
        return null;
    }
}
