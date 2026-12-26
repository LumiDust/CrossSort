// Subtype IDs are persisted in user rules. Don't recycle a value when a
// source is retired. -1 and -2 are cross-category families, not game IDs.
const fs=require('node:fs')
const groups=[{name:'鱼王与鱼皇',dest:'auto'},{name:'特殊素材',dest:'auto'}]
const subtypes=[
  [172,-1,'绝武（绝境战武器与盾）'],[173,-1,'零式装备'],[174,-1,'普通八人本装备'],
  [175,-1,'24 人团本装备'],[176,-1,'四人本装备（迷宫挑战）'],[177,-1,'极神与高难讨伐装备'],
  [178,-1,'其他讨伐装备'],[179,-1,'配方制作装备'],[180,-1,'巴哈姆特大迷宫装备'],
  [207,-1,'神典石装备'],[208,-1,'深层迷宫武器'],[209,-1,'PvP 兑换装备'],
  [210,-1,'工票兑换装备'],[211,-1,'狩猎兑换装备'],[212,-1,'改良型制作装备'],[213,-1,'金碟币兑换装备'],
  [181,47,'鱼王（不含鱼皇）'],[182,47,'鱼皇'],[183,47,'海钓水产'],[184,47,'海钓蓝鱼'],
  [185,47,'烹饪配方水产'],[186,47,'宇宙探索水产'],
  [190,-2,'副本掉落素材'],[191,-2,'古武 · 黄道武器素材'],[192,-2,'古武 · 元灵武器素材'],
  [193,-2,'禁地优雷卡素材'],[194,-2,'部队工房与远航素材'],[195,-2,'特殊兑换素材'],
  [196,-2,'重建 · 待检与原料'],[197,-2,'重建 · 已检查'],[198,-2,'天钢工具改良'],
  [199,-2,'莫雯卓越工具改良'],[200,-2,'老主顾交纳'],[201,-2,'任务与委托采集'],
  [202,-2,'友好部族交纳'],[203,-2,'精选素材与精油'],[204,-2,'特殊强化素材'],
  [205,48,'磨刀石与研磨剂'],[206,48,'砖瓦与石料']
].map(([id,parent,name])=>({id,parent,name}))

// A piece can be obtainable both directly and via a coffer or exchange.
// Correlate by item ID, never by item level, item colour or equipment name.
function equipment({items,payments,duties,craftedGear,tomestones,scrips}){
  const byId=new Map(items.map(a=>[a[0],a]))
  const dutyItems=new Map(fs.readFileSync(__dirname+'/../design/duty-item.csv','utf8').trim().split(/\r?\n/).map(line=>{
    const [d,...ids]=line.split(',').map(Number)
    return [d,ids]
  }))
  const results=new Map(), normalTokens=new Set()
  // First six ultimates have a duty/drop entry. The Kefka totem is also
  // verified in the CN shop and on Huiji (物品:小丑图腾).
  const ultimateTokens=new Set([21197,23175,28633,36810,38951,44743,52321])
  const ordinaryTrials=new Set(['伊弗利特歼灭战','泰坦歼灭战','迦楼罗歼灭战','莫古力贤王歼灭战','奥丁歼灭战'])
  for(const d of duties){
    const ids=dutyItems.get(d.id)??[]
    let source
    if(d.type===2 && d.players===4 && d.parties===1)source=176
    if(d.type===4)source=ordinaryTrials.has(d.name)?178:177
    if(d.type===5 && d.players===8){
      // The Second Coil and its savage variant share drops.
      source=d.parties===3?175:d.name.includes('巴哈姆特')?180:d.name.includes('零式')?173:174
    }
    for(const id of ids){
      const item=byId.get(id)
      if(!item)continue
      if(item[9] && source)results.set(id,source)
      if(!item[9] && source===174)normalTokens.add(id)
      if(d.type===28 && item[1].endsWith('图腾'))ultimateTokens.add(id)
    }
  }
  const tomeGear=new Set(tomestones)
  for(const [key,costs] of Object.entries(payments)){
    const id=Number(key)
    if(!byId.get(id)?.[9])continue
    const costsMatch=re=>costs.some(i=>re.test(byId.get(i)?.[1]??''))
    if(costs.some(i=>ultimateTokens.has(i)))results.set(id,172)
    else if(costsMatch(/^(第[1-4]页.+断章|(?:德尔塔|西格玛|阿尔法)战斗记录之[一二三四])$/))results.set(id,173)
    else if(costs.some(i=>normalTokens.has(i)))results.set(id,174)
    else if(costsMatch(/图腾$/))results.set(id,177)
    else if(!results.has(id)){
      if(costsMatch(/聚魔柄$/))results.set(id,208)
      else if(costsMatch(/^(解放军的票据|罗刹的票据|(?:游末邦|拉札罕|永护塔)的[一二三]类票据)$/))results.set(id,212)
      else if(byId.get(id)[1].startsWith('改良型') && costs.some(i=>tomeGear.has(i)))results.set(id,207)
    }
  }
  for(const id of craftedGear)if(!results.has(id))results.set(id,179)
  for(const id of tomestones)if(!results.has(id))results.set(id,207)
  for(const id of scrips)if(!results.has(id))results.set(id,210)
  for(const [key,costs] of Object.entries(payments)){
    const id=Number(key)
    if(results.has(id))continue
    const currencies=costs.map(i=>byId.get(i)?.[1])
    if(currencies.some(n=>n==='狼印战绩'||n==='战利水晶'))results.set(id,209)
    else if(currencies.some(n=>['同盟徽章','兵团徽章','怪物狩猎的战利品'].includes(n)))results.set(id,211)
    else if(currencies.includes('金碟币'))results.set(id,213)
  }
  return results
}

const bySort=new Map()
function material(sorts,sub,group=16){
  for(const sort of sorts)bySort.set(sort,[sub,group])
}
material([18],190)
material([42],191)
material([43],192)
material([44],193)
material([53],194)
material([55],195)
material([38],196,13)
material([64],197,13)
material([39,40,65],198,13)
material([77,79,81],199,13)
material([31,32,33,34,35,36,69,72,78,80,83,91],200,13)
material([19],201,13)
material([28,29,75,85],202,13)
material([74],203)
material([87,88,89],204)
function classify(catalog){
  const gear=equipment(catalog), emperors=new Set(catalog.emperors)
  return a=>{
    const [id,name,ui,,sort]=a
    if(a[9])return [gear.get(id)]
    if(ui<47||ui>54)return []
    if(ui===47){
      if(sort===14)return [emperors.has(id)?182:181,15]
      if(sort===15)return [a[12]===3?184:183,16]
      if(sort===0)return [186,13]
      if((sort===13||sort===16)&&(a[14]&128))return [185,6]
    }
    if(bySort.has(sort))return bySort.get(sort)
    if(ui===48 && /磨刀石|研磨剂/.test(name))return [205,11]
    if(ui===48 && /^(切石|砖块|烧结砖|瓦片)$/.test(name))return [206,11]
    return []
  }
}
module.exports={groups,subtypes,classify}
