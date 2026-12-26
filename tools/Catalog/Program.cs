using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

if(args.Length!=2 && !(args.Length==4 && args[2]=="--coffers")) throw new ArgumentException("Catalog <game directory> <output directory> [--coffers ItemSupplement.csv]");
var version=File.ReadAllText(Path.Combine(args[0],"ffxivgame.ver")).Trim();
using var game=new GameData(Path.Combine(args[0],"sqpack"),new LuminaOptions{DefaultExcelLanguage=Language.ChineseSimplified});
if(args.Length==4){CofferHints.Export(game,args[3],args[1]);return;}
var duties=game.GetExcelSheet<ContentFinderCondition>()
    .Where(d=>!d.Name.IsEmpty && d.ContentType.RowId is 2 or 4 or 5 or 28)
    .Select(d=>new {id=d.RowId,name=d.Name.ToString(),type=d.ContentType.RowId,
        players=d.ContentMemberType.Value.MembersPerParty,parties=d.ContentMemberType.Value.PartyCount}).ToArray();
// Separate virtual tomestone and scrip slots from normal item IDs.
var tomestones=new SortedSet<uint>();
var scrips=new SortedSet<uint>();
var payments=new Dictionary<uint,HashSet<uint>>();
foreach(var shop in game.GetExcelSheet<SpecialShop>())
    foreach(var listing in shop.Item)
        foreach(var reward in listing.ReceiveItems){
            var id=reward.Item.RowId;
            if(id==0 || reward.Item.Value.EquipSlotCategory.RowId==0)continue;
            foreach(var cost in listing.ItemCosts){
                if(cost.CurrencyCost==0)continue;
                if(cost.CostType==2){tomestones.Add(id);continue;}
                if(cost.CostType==3){
                    if(cost.ItemCost.RowId is 2 or 4 or 6 or 7)scrips.Add(id);
                    continue;
                }
                if(cost.ItemCost.RowId==0)continue;
                if(!payments.TryGetValue(id,out var costs))payments[id]=costs=[];
                costs.Add(cost.ItemCost.RowId);
            }
        }
var emperors=game.GetExcelSheet<Item>().Where(i=>i.ItemUICategory.RowId==47 && i.ItemSortCategory.RowId==14 &&
    i.Description.ToString().Contains("之皇")).Select(i=>i.RowId).ToArray();
var ui=game.GetExcelSheet<ItemUICategory>().OrderBy(x=>x.OrderMajor).ThenBy(x=>x.OrderMinor)
    .Select(x=>new {id=x.RowId,name=x.Name.ExtractText(),major=x.OrderMajor,minor=x.OrderMinor}).ToArray();
var search=game.GetExcelSheet<ItemSearchCategory>().OrderBy(x=>x.Category).ThenBy(x=>x.Order)
    .Select(x=>new {id=x.RowId,name=x.Name.ExtractText(),category=x.Category,order=x.Order}).ToArray();
var sort=game.GetExcelSheet<ItemSortCategory>().Select(x=>new {id=x.RowId,param=x.Param}).ToArray();
var recipes=new Dictionary<uint,int>();
var craftedGear=new SortedSet<uint>();
foreach(var recipe in game.GetExcelSheet<Recipe>()){
    if(recipe.ItemResult.RowId==0)continue;
    if(recipe.ItemResult.Value.EquipSlotCategory.RowId!=0)craftedGear.Add(recipe.ItemResult.RowId);
    foreach(var ingredient in recipe.Ingredient){
        if(ingredient.RowId>0)recipes[ingredient.RowId]=recipes.GetValueOrDefault(ingredient.RowId)|(1<<(int)recipe.CraftType.RowId);
    }
}
var jobs=game.GetExcelSheet<ClassJobCategory>().Select(c=>new {id=c.RowId,name=c.Name.ExtractText(),
    craft=c.CRP||c.BSM||c.ARM||c.GSM||c.LTW||c.WVR||c.ALC||c.CUL,
    gather=c.MIN||c.BTN||c.FSH,
    battle=c.GLA||c.PGL||c.MRD||c.LNC||c.ARC||c.CNJ||c.THM||c.PLD||c.MNK||c.WAR||c.DRG||c.BRD||c.WHM||c.BLM||c.ACN||c.SMN||c.SCH||c.ROG||c.NIN||c.MCH||c.DRK||c.AST||c.SAM||c.RDM||c.BLU||c.GNB||c.DNC||c.RPR||c.SGE||c.VPR||c.PCT}).ToArray();
var crafts=game.GetExcelSheet<CraftType>().Select(c=>new {id=c.RowId,name=c.Name.ExtractText()}).ToArray();
var items=game.GetExcelSheet<Item>().Where(i=>!string.IsNullOrWhiteSpace(i.Name.ExtractText()))
    .Select(i=>new object[]{i.RowId,i.Name.ExtractText(),i.ItemUICategory.RowId,i.ItemSearchCategory.RowId,i.ItemSortCategory.RowId,
        i.StackSize,i.CanBeHq,i.LevelItem.RowId,i.LevelEquip,i.EquipSlotCategory.RowId,i.IsUntradable,i.IsUnique,i.Rarity,i.ClassJobCategory.RowId,recipes.GetValueOrDefault(i.RowId),i.ItemAction.Value.Action.RowId}).ToArray();
var data=new {version,ui,search,sort,jobs,crafts,duties,payments,tomestones,scrips,emperors,craftedGear,
    fields="id,name,ui,search,sort,stack,hq,itemLevel,equipLevel,equipSlot,untradable,unique,rarity,jobCategory,craftMask,action".Split(','),items};
Directory.CreateDirectory(args[1]);
var json=JsonSerializer.Serialize(data,new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
File.WriteAllText(Path.Combine(args[1],"catalog-data.js"),"const catalog="+json+";\n");
string Q(string s)=>"\""+s.Replace("\"","\"\"")+"\"";
using var csv=new StreamWriter(Path.Combine(args[1],"国服物品分类.csv"),false,new UTF8Encoding(true));
csv.WriteLine("表,行ID,游戏原名,OrderMajor或Category,OrderMinor或Order,具名物品行数,示例物品");
void Row(string table,uint id,string name,int group,int order,int index){
    var matches=items.Where(a=>(uint)a[index]==id).ToArray();
    csv.WriteLine($"{table},{id},{Q(name)},{group},{order},{matches.Length},{Q(string.Join("、",matches.Take(3).Select(a=>a[1])))}");
}
foreach(var x in ui)Row("ItemUICategory",x.id,x.name,x.major,x.minor,2);
foreach(var x in search)Row("ItemSearchCategory",x.id,x.name,x.category,x.order,3);
Console.WriteLine($"{version}: UI {ui.Length}, search {search.Length}, sort {sort.Length}, named items {items.Length}");
