const fs = require('node:fs'), vm = require('node:vm')
// NQ mask, HQ mask, primary family, optional original material form.
const stride=6
const context = vm.createContext({stride,preset:require('../design/四雇员默认预设.json')})
for(const name of ['catalog-data','rules'])
  vm.runInContext(fs.readFileSync(__dirname+'/../design/'+name+'.js','utf8'),context)
const ids = vm.runInContext(`
  if(preset.groups.length>16) throw Error('preset mask overflow')
  const lookup=new Uint8Array(stride*(1+Math.max(...catalog.items.map(a=>a[0]))))
  for (const [i,q] of ['NQ','HQ'].entries())
    for(const [id,r] of evaluate(preset,q)){
      const mask=r.matches.reduce((n,g)=>n|(1<<g),0)
      lookup[id*stride+2*i]=mask&255
      lookup[id*stride+2*i+1]=mask>>8
    }
  const subKeys=Array.from(splits.keys())
  for(const [id,key] of subByID)lookup[id*stride+4]=subKeys.indexOf(key)+1
  lookup`,context)
const origins=require('./origins.cjs')
const groups=[...context.preset.groups,...origins.groups]
if(groups.length!==16 || groups[12].name!=='重建与委托材料')throw Error('Check persisted preset group IDs')
const ui=vm.runInContext('catalog.ui.filter(x=>x.name)',context)
const sub=vm.runInContext('Array.from(splits.values())',context).map((s,i)=>({...s,id:i+1}))
const {rules,rest}=require('./subtypes.cjs')
// Keep the original group and subtype IDs unchanged. Fallback IDs occupy
// a separate range so appending a more specific rule never renumbers them.
if(sub.length!==42 || rules.length>177 || rest.length>36)throw Error('Check saved subtype IDs before extending the preset')
const extra=[...rules.map((s,i)=>({...s,id:i+43})),...rest.map((s,i)=>({...s,id:i+220}))]
sub.push(...extra,...origins.subtypes)
if(new Set(sub.map(s=>s.id)).size!==sub.length || sub.some(s=>s.id>255))throw Error('Subtype ID collision')
const byParent=new Map()
for(const s of extra){
  if(!byParent.has(s.parent))byParent.set(s.parent,[])
  byParent.get(s.parent).push(s)
}
for(const a of vm.runInContext('catalog.items',context)){
  const defs=byParent.get(a[2])
  if(!defs)continue
  const offset=a[0]*stride+4
  if(ids[offset])throw Error('Cannot replace existing subtype for '+a[0])
  ids[offset]=defs.find(s=>s.match(a))?.id??0
}
const catalog=vm.runInContext('catalog',context)
const classify=origins.classify(catalog)
const counts=new Map()
for(const a of catalog.items){
  const [family,group]=classify(a)
  if(!family)continue
  const offset=a[0]*stride
  // Explicit selections like 板材 and 重建与改良 remain valid even when
  // a different family now determines default routing and sort order.
  if(ids[offset+4]<220)ids[offset+5]=ids[offset+4]
  ids[offset+4]=family
  counts.set(family,(counts.get(family)??0)+1)
  // Replace both defaults. An earlier broad material mask would otherwise
  // intercept the item before the new group in existing saved priorities.
  if(group)for(const pos of [offset,offset+2]){
    const mask=1<<(group-1)
    ids[pos]=mask&255
    ids[pos+1]=mask>>8
  }
}
for(const {id,name} of origins.subtypes){
  if(!counts.has(id))throw Error('Missing source: '+name)
  console.log(id,name,counts.get(id))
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
    public const int UltimateSub = 172;
    public const int RowSize = ${stride};
    public static readonly (int Id,int Parent,string Pattern)[] Patterns = [${extra.filter(x=>x.pattern).map(x=>'('+x.id+','+x.parent+','+JSON.stringify(x.pattern)+')').join(',')}];
    public static readonly string[] Names = ["未分组", ${groups.map(g=>JSON.stringify(g.name)).join(', ')}, ..LiveRules.Names];
    public static readonly string[] Defaults = ["auto", ${groups.map(g=>JSON.stringify(g.dest)).join(', ')}, ..LiveRules.Defaults];
    public static readonly uint[] Front = [${Object.keys(context.preset.exceptions).filter(id=>context.preset.exceptions[id]==='front').join(',')}];
    public static readonly HashSet<uint> ShopClothes = [${mall.join(',')}];
    public static readonly HashSet<int> Weapons = [11,${ui.filter(x=>x.major===1).map(x=>x.id).join(',')}];
    public static readonly (int Id,string Name)[] Categories = [${ui.map(x=>'('+x.id+','+JSON.stringify(x.name)+')').join(',')}];
    public static readonly (int Id,int Parent,string Name)[] Subtypes = [${sub.map(x=>'('+x.id+','+x.parent+','+JSON.stringify(x.name)+')').join(',')}, ..LiveRules.Families];
}
`)
