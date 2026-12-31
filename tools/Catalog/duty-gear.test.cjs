const {test}=require('node:test')
const assert=require('node:assert/strict')
const {select,generate}=require('./duty-gear.cjs')

const catalog={
  version:'test',
  fields:['id','name','equipSlot','equipLevel','jobCategory','stack'],
  duties:[{id:10,name:'Duty A',type:2},{id:11,name:'Duty B',type:5},{id:12,name:'Other',type:7}],
  items:[
    [101,'Necklace',10,85,1,1],[102,'Ring',12,85,1,1],[103,'Material',0,1,0,99],
    [104,'Belt',6,50,1,1],[105,'Crystal',17,30,1,1],[106,'',9,85,1,1],
    [107,'Unusable',9,85,0,1],[108,'Coffer',0,1,0,1]
  ]
}

test('keeps each duty independent and distinct regardless of row order',()=>{
  const a='11,102,101\r\n10,102,102,103,50,104,105,106,107,108\r\n12,101\r\n99,101'
  assert.deepEqual(select(catalog,a),[[10,[102]],[11,[101,102]]])
  assert.equal(generate(catalog,a),generate(catalog,'10,102\n11,101,102'))
})

test('unknown rewards and empty equipment lists cannot produce partial goals',()=>{
  assert.deepEqual(select(catalog,'10,101,200\n11,103,108'),[])
  assert.throws(()=>generate(catalog,'10,103'),/No collectible/)
})

test('rejects partial input, duplicated CFC rows and changed columns',()=>{
  assert.throws(()=>select(catalog,'10,101,'),/Malformed/)
  assert.throws(()=>select(catalog,'10,101\n10,102'),/Duplicate/)
  assert.throws(()=>select({...catalog,fields:[]},'10,101'),/columns/)
})
