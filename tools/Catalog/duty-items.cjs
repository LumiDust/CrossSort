// Source: Critical-Impact/LuminaSupplemental, src/LuminaSupplemental.Excel/Generated.
// Keep intermediate data out of the plugin. Regenerate alongside catalog-data.js.
const fs=require('node:fs'), path=require('node:path')
function build(read){
  const rows=(name,header)=>{
    const lines=read(name).trim().split(/\r?\n/)
    if(!lines.shift().startsWith(header))throw Error('Unexpected columns: '+name)
    return lines.map(line=>line.split(',').map(Number))
  }
  const chests=new Map(rows('DungeonChest','RowId,ChestNo,ContentFinderConditionId,').map(r=>[r[0],r[2]]))
  const drops=new Map(), boxes=new Map()
  function add(map,key,id){
    if(!key||!id)throw Error('Missing duty, chest or item')
    if(!map.has(key))map.set(key,new Set())
    map.get(key).add(id)
  }
  for(const [,i,d] of rows('DungeonBossChest','RowId,ItemId,ContentFinderConditionId,'))add(drops,d,i)
  for(const [,d,,i] of rows('DungeonBossDrop','RowId,ContentFinderConditionId,FightNo,ItemId,'))add(drops,d,i)
  for(const [,i,c] of rows('DungeonChestItem','RowId,ItemId,ChestId,'))add(drops,chests.get(c),i)
  for(const [i,b,k] of rows('ItemSupplement','ItemId,SourceItemId,ItemSupplementSource,'))
    if(k===3||k===7)add(boxes,b,i)
  for(const items of drops.values())
    for(const id of [...items])for(const reward of boxes.get(id)??[])items.add(reward)
  return [...drops].sort(([a],[b])=>a-b).map(([d,ids])=>[d,...ids].join(',')).join('\n')+'\n'
}
if(require.main===module){
  const dir=process.argv[2]
  if(!dir)throw Error('Usage: node tools/Catalog/duty-items.cjs <LuminaSupplemental Generated directory>')
  const csv=build(name=>fs.readFileSync(path.join(dir,name+'.csv'),'utf8'))
  fs.writeFileSync(path.resolve(__dirname,'../../design/duty-item.csv'),csv)
}
module.exports=build
