'use strict'
// Order is significant: first match wins within each native category.
const gemNames=new Set(catalog.items.filter(a=>a[2]===48&&a[1].endsWith('原石')).map(a=>a[1].slice(0,-2)))
const splitRules={
 48:[
 ['rebuild','重建与改良',a=>[38,39,40,64,65].includes(a[4])||/重建用|改良用/.test(a[1])],
 ['specialOre','交纳与特供',a=>/收藏|特选|采掘队用|草原的|特供/.test(a[1])],
 ['boss','特殊掉落素材',a=>a[4]===18],
 ['slag','矿渣与粉末',a=>/矿渣|粉末|细灰|岩粉/.test(a[1])],
 ['ore','矿石与矿砂',a=>/矿|铁沙|金沙|银沙|砂金|沙金/.test(a[1])],
 ['raw','宝石原石',a=>/原石$/.test(a[1])],
 ['gem','宝石与珍珠',a=>gemNames.has(a[1])||/珍珠|眼石|光石|宝石|琥珀|玛瑙|翡翠|碧玺|宝玉/.test(a[1])],
 ['crystal','晶体与石英',a=>/水晶|晶簇|石英|晶石|棱晶/.test(a[1])],
 ['rock','岩石与砂土',a=>/岩|沙|砂|砾|大理石|黏土|粘土|泥|石材|卵石|圆石|黑曜石|板石/.test(a[1])],
 ['stoneRest','石材待细分',()=>true]],
 61:[
 ['gearBox','装备与武器箱',a=>[4647,29153].includes(a[15])],
 ['portrait','肖像教材',a=>a[15]===29459],
 ['style','发型与表情教材',a=>a[15]===2633],
 ['fashion','时尚与面部配饰',a=>[20086,37312].includes(a[15])],
 ['book','冒险录',a=>a[15]===25174],
 ['card','幻卡包与记录',a=>[2120,19743,43141,43142].includes(a[15])],
 ['map','藏宝地图',a=>a[4]===60],
 ['event','烟花与纪念品',a=>/烟花|礼花|魔法棱晶|纪念|之证$/.test(a[1])],
 ['estate','雇用契约与部队用品',a=>[50,53].includes(a[4])],
 ['handin','收藏与交纳',a=>/收藏用|面向收藏家|特选/.test(a[1])],
 ['project','重建与工具改良',a=>[38,40,65,70].includes(a[4])||/改良用|卓越工具/.test(a[1])],
 ['token','兑换物与古钱',a=>[54,55].includes(a[4])||/古钱|代币|票据|图腾|兑换券/.test(a[1])],
 ['delivery','委托用品与零件',a=>[28,29,30,31,32,33,34,35,36,69,72,76,78,80,83,90,91].includes(a[4])||/部件|必需品|的材料/.test(a[1])],
 ['miscMat','配方材料',a=>a[14]!==0],
 ['miscRest','杂货待细分',()=>true]],
 63:[
 ['mount','坐骑召唤物',a=>a[15]===1322],
 ['barding','陆行鸟装甲',a=>a[15]===1013],
 ['race','陆行鸟竞赛',a=>a[4]===52],
 ['recipe','制作秘籍',a=>a[15]===2136],
 ['lore','采集传承录',a=>a[15]===4107],
 ['travel','传送与详细地图',a=>/传送网使用券|详细地图|以太摆锤|传送券/.test(a[1])],
 ['manual','经验指南',a=>a[15]===816],
 ['wheel','部队充能转轮',a=>a[4]===53],
 ['field','特殊战场物资',a=>[44,48,86,89].includes(a[4])],
 ['upgrade','强化与兑换',a=>a[4]===55],
 ['relic','古武与魂晶',a=>[42,43].includes(a[4])],
 ['coins','货币与点数',a=>a[4]===3],
 ['island','无人岛物资',a=>a[4]===0&&/海岛|无人岛|谢尔达莱/.test(a[1])],
 ['cosmos','宇宙探索物资',a=>a[4]===0&&/宇宙|月面|探索用/.test(a[1])],
 ['system','特殊库存待核对',a=>a[4]===0],
 ['supply','委托与制作物资',a=>[19,24,27].includes(a[4])||!!a[14]],
 ['otherRest','其他待细分',()=>true]]
}
const splits=new Map(),subByID=new Map(),jobs=new Map(catalog.jobs.map(j=>[j.id,j]))
for(const [parent,list] of Object.entries(splitRules))for(const [key,name] of list)splits.set(key,{parent:+parent,name,count:0})
for(const a of catalog.items)if(splitRules[a[2]]){
 const sub=splitRules[a[2]].find(r=>r[2](a))[0]
 subByID.set(a[0],sub);splits.get(sub).count++
}
const groupData=(name,dest,types=[],subs=[],blocks=[])=>({name,dest,types,subs,blocks,join:'any',allItems:false,include:[],exclude:[]})
const line=(field,value,op='eq')=>({field,value:String(value),op})
const block=(...lines)=>({mode:'all',lines})
function initial(){
 const gear=[...idsOf(1),...idsOf(2),...idsOf(3),40,41,42,43]
 return {schema:2,version:catalog.version,groups:[
 groupData('矿石与金属','B',[49],['ore','slag']),
 groupData('战斗装备','A',gear,[],[block(line('role','battle'),line('slot','yes'))]),
 groupData('生产采集装备','A',gear,[],[block(line('role','craft')),block(line('role','gather'))]),
 groupData('通用与外观装备','A',gear,[],[block(line('role','mixed'))]),
 groupData('木材与纺织','C',[50,51,52,53]),
 groupData('炼金与烹饪','C',[44,45,46,47,54]),
 groupData('幻化用品','D',[55,60],['fashion','style'],[block(line('category',60,'ne')),block(line('name','幻','contains'))]),
 groupData('家具与建材','D',[57,...Array.from({length:17},(_,i)=>64+i),82,95],['estate']),
 groupData('收藏与活动物品','D',[81,85,86,94],['mount','portrait','card','event','book','barding','handin','specialOre','map','recipe','lore']),
 groupData('宝石与晶体','B',[],['raw','gem','crystal']),
 groupData('岩石与砂土','B',[],['rock']),
 groupData('装备箱与兑换物','D',[],['gearBox','token','upgrade']),
 groupData('重建与委托材料','C',[],['rebuild','project','delivery','supply','miscMat']),
 groupData('旅行与经验指南','bag',[],['travel','manual'])
 ],exceptions:{7569:'front'}}
}
const fields={
 name:['物品名称','text'],category:['显示类别','enum',Object.fromEntries(catalog.ui.filter(c=>c.name).map(c=>[c.id,c.name]))],
 sub:['细分类别','enum',Object.fromEntries([...splits].map(([key,s])=>[key,s.name]))],
 search:['搜索类别','enum',Object.fromEntries(catalog.search.map(c=>[c.id,c.name]).filter(([id,n])=>n||!id).map(([id,n])=>[id,(n||'未指定')+' #'+id]))],
 role:['职业范围','enum',{battle:'仅战斗职业',craft:'生产（非战斗）',gather:'采集（非战斗）',mixed:'战斗与生产采集通用'}],
 job:['适用职业组','enum',Object.fromEntries(catalog.jobs.filter(j=>j.name).map(j=>[j.id,j.name]))],
 recipe:['用于配方','enum',Object.fromEntries(catalog.crafts.map(c=>[c.id,c.name]))],
 rarity:['稀有度','enum',{1:'白色 · 1',2:'绿色 · 2',3:'蓝色 · 3',4:'紫色 · 4',7:'以太 · 7'}],
 ilvl:['物品品级','number',7],level:['装备等级','number',8],stack:['堆叠上限','number',5],
 trade:['可交易','bool'],slot:['可装备','bool'],hq:['可有 HQ','bool'],unique:['独有','bool'],
 quality:['实际品质（模拟）','enum',{NQ:'普通 NQ',HQ:'高品质 HQ'}],id:['物品 ID','number',0]
}
const ops={text:{contains:'包含',notContains:'不包含',prefix:'开头是',suffix:'结尾是',eq:'等于',ne:'不等于'},enum:{eq:'是',ne:'不是'},bool:{eq:'是'},number:{eq:'=',ne:'≠',ge:'≥',le:'≤',gt:'>',lt:'<'}}
let quality='NQ'
function testLine(a,l,q=quality){
 const [,,arg]=fields[l.field],v=l.value
 if(v==='')return false
 let actual,job=jobs.get(a[13])
 switch(l.field){
 case 'name':actual=a[1].toLowerCase();break
 case 'category':actual=a[2];break
 case 'sub':actual=subByID.get(a[0])||'';break
 case 'search':actual=a[3];break
 case 'role':actual=!!job&&({battle:job.battle&&!job.craft&&!job.gather,craft:job.craft&&!job.battle,gather:job.gather&&!job.battle,mixed:job.battle&&(job.craft||job.gather)})[v];return l.op==='ne'?!actual:actual
 case 'job':actual=a[13];break
 case 'recipe':return Boolean(a[14]&(1<<Number(v)))===(l.op==='eq')
 case 'rarity':actual=a[12];break
 case 'trade':return !a[10]===(v==='yes')
 case 'slot':return Boolean(a[9])===(v==='yes')
 case 'hq':return a[6]===(v==='yes')
 case 'unique':return a[11]===(v==='yes')
 case 'quality':actual=a[6]?q:'NQ';break
 case 'level':if(!a[9])return false;actual=a[8];break
 default:actual=a[arg]
 }
 const s=l.field==='name'?v.toLowerCase():v
 switch(l.op){
 case 'eq':return String(actual)===s
 case 'ne':return String(actual)!==s
 case 'ge':return actual>=+s
 case 'le':return actual<=+s
 case 'gt':return actual>+s
 case 'lt':return actual<+s
 case 'contains':return actual.includes(s)
 case 'notContains':return !actual.includes(s)
 case 'prefix':return actual.startsWith(s)
 case 'suffix':return actual.endsWith(s)
 }
 return false
}
const joinTest=(mode,a,f)=>mode==='all'?a.every(f):a.some(f)
function conditional(a,g,q=quality){
 return !g.blocks.length||joinTest(g.join,g.blocks,b=>joinTest(b.mode,b.lines,l=>testLine(a,l,q)))
}
function compile(g){
 const exclude=new Set(g.exclude),include=new Set(g.include),types=new Set(g.types),subs=new Set(g.subs)
 return (a,q)=>!exclude.has(a[0])&&(include.has(a[0])||((g.allItems||types.has(a[2])||subs.has(subByID.get(a[0])))&&conditional(a,g,q)))
}
function evaluate(data,q=quality){
 const rules=data.groups.map(compile),out=new Map()
 for(const a of catalog.items){
  const matches=[]
  rules.forEach((r,i)=>{if(r(a,q))matches.push(i)})
  const exception=data.exceptions[a[0]],winner=matches[0],base=data.groups[winner]?.dest??'auto'
  out.set(a[0],{matches,exception,winner,dest:exception||base,base})
 }
 return out
}
