import test from 'node:test';
import assert from 'node:assert/strict';
import {createProtocol} from '../server/protocol.mjs';
const rpc=(name,args)=>({jsonrpc:'2.0',id:1,method:'tools/call',params:{name,arguments:args}});
const change={viewId:'311',expectedName:'MẶT BẰNG TẦNG 01',newName:'FLOOR PLAN LEVEL 01'};
test('floor-plan list is read-only but rename is explicitly write-capable',async()=>{
  const handle=createProtocol({callBridge:async()=>({})});
  const tools=(await handle({jsonrpc:'2.0',id:1,method:'tools/list'})).result.tools;
  assert.equal(tools.find(t=>t.name==='bimtd_floor_plans')?.annotations.readOnlyHint,true);
  assert.equal(tools.find(t=>t.name==='bimtd_rename_floor_plans')?.annotations.readOnlyHint,false);
});
test('rename forwards exact document, IDs and dry run choice; never drops identity',async()=>{
  const calls=[];const h=createProtocol({callBridge:async(...a)=>{calls.push(a);return {};}});
  const r=await h(rpc('bimtd_rename_floor_plans',{documentKey:'doc-key',changes:[change],dryRun:false}));
  assert.equal(r.result?.isError,false);
  assert.deepEqual(calls,[['rename_floor_plans',{documentKey:'doc-key',changes:[change],dryRun:false}]]);
});
test('invalid rename requests cannot reach the bridge',async()=>{
  const h=createProtocol({callBridge:()=>{throw Error('Must not dispatch');}});
  for(const args of [{changes:[change]},{documentKey:'x',changes:[]},{documentKey:'x',changes:[{...change,viewId:'1;code'}]},{documentKey:'x',changes:[change],dryRun:'false'},{documentKey:'x',changes:[{...change,newName:'Level 02'}]}])
    assert.equal((await h(rpc('bimtd_rename_floor_plans',args))).error?.code,-32602);
});
test('floor-plan inventory supports bounded pagination',async()=>{
  let called;const h=createProtocol({callBridge:async(...args)=>{called=args;return {};}});
  const r=await h(rpc('bimtd_floor_plans',{offset:500,limit:200}));
  assert.equal(r.result?.isError,false);assert.deepEqual(called,['floor_plans',{offset:500,limit:200}]);
});
