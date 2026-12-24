const fs = require('node:fs'), vm = require('node:vm')
const context = vm.createContext({preset:require('../design/四雇员默认预设.json')})
for(const name of ['catalog-data','rules'])
  vm.runInContext(fs.readFileSync(__dirname+'/../design/'+name+'.js','utf8'),context)
const ids = vm.runInContext(`
  if(preset.groups.length>16) throw Error('preset mask overflow')
  const lookup=new Uint8Array(5*(1+Math.max(...catalog.items.map(a=>a[0]))))
  for (const [i,q] of ['NQ','HQ'].entries())
    for(const [id,r] of evaluate(preset,q)){
      const mask=r.matches.reduce((n,g)=>n|(1<<g),0)
      lookup[id*5+2*i]=mask&255
      lookup[id*5+2*i+1]=mask>>8
    }
  const subKeys=Array.from(splits.keys())
  for(const [id,key] of subByID)lookup[id*5+4]=subKeys.indexOf(key)+1
  lookup`,context)
const groups=context.preset.groups
const ui=vm.runInContext('catalog.ui.filter(x=>x.name)',context)
const sub=vm.runInContext('Array.from(splits.values())',context).map((s,i)=>({...s,id:i+1}))
const {rules,rest}=require('./subtypes.cjs')
// Keep the original masks and subtype IDs unchanged. Fallback IDs occupy
// a separate range so appending a more specific rule never renumbers them.
if(sub.length!==42 || rules.length>177 || rest.length>36)throw Error('Check saved subtype IDs before extending the preset')
const extra=[...rules.map((s,i)=>({...s,id:i+43})),...rest.map((s,i)=>({...s,id:i+220}))]
sub.push(...extra)
const byParent=new Map()
for(const s of extra){
  if(!byParent.has(s.parent))byParent.set(s.parent,[])
  byParent.get(s.parent).push(s)
}
for(const a of vm.runInContext('catalog.items',context)){
  const defs=byParent.get(a[2])
  if(!defs)continue
  const offset=a[0]*5+4
  if(ids[offset])throw Error('Cannot replace existing subtype for '+a[0])
  ids[offset]=defs.find(s=>s.match(a))?.id??0
}
fs.writeFileSync(__dirname+'/preset.bin',ids)
const boxSub=vm.runInContext("Array.from(splits.keys()).indexOf('gearBox')+1",context)
if(!boxSub)throw Error('Missing gearBox subtype')
const mall=require('./mogstation-cn-ids.json').ids
fs.writeFileSync(__dirname+'/Groups.g.cs',`// Generated from the shared preview preset by preset.cjs
namespace CrossSort;
internal static class Groups
{
    public const int GearBoxSub = ${boxSub};
    public static readonly string[] Names = ["未分组", ${groups.map(g=>JSON.stringify(g.name)).join(', ')}];
    public static readonly string[] Defaults = ["auto", ${groups.map(g=>JSON.stringify(g.dest)).join(', ')}];
    public static readonly uint[] Front = [${Object.keys(context.preset.exceptions).filter(id=>context.preset.exceptions[id]==='front').join(',')}];
    public static readonly HashSet<uint> ShopClothes = [${mall.join(',')}];
    public static readonly HashSet<int> Weapons = [11,${ui.filter(x=>x.major===1).map(x=>x.id).join(',')}];
    public static readonly (int Id,string Name)[] Categories = [${ui.map(x=>'('+x.id+','+JSON.stringify(x.name)+')').join(',')}];
    public static readonly (int Id,int Parent,string Name)[] Subtypes = [${sub.map(x=>'('+x.id+','+x.parent+','+JSON.stringify(x.name)+')').join(',')}];
}
`)
