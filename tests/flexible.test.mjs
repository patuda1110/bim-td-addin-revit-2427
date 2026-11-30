import test from 'node:test';
import assert from 'node:assert/strict';
import {createProtocol} from '../server/protocol.mjs';
const req=(name,args)=>({jsonrpc:'2.0',id:1,method:'tools/call',params:{name,arguments:args}});
test('flexible tools exist and code/command tools never advertise read-only',async()=>{
  const h=createProtocol({callBridge:async()=>({})});const tools=(await h({jsonrpc:'2.0',id:1,method:'tools/list'})).result.tools;
  for(const name of ['bimtd_api_search','bimtd_api_member','bimtd_capabilities','bimtd_commands','bimtd_ribbon','bimtd_post_command','bimtd_execute_csharp'])assert.ok(tools.some(t=>t.name===name),name);
  for(const name of ['bimtd_post_command','bimtd_execute_csharp'])assert.equal(tools.find(t=>t.name===name).annotations.readOnlyHint,false);
});
test('script schema validates code, modes and explicit execution shape',async()=>{
  const calls=[];const h=createProtocol({callBridge:async(...args)=>{calls.push(args);return {};}});
  const args={code:'return new { count = 2 };',compileOnly:false,mode:'transaction',documentKey:'current-doc',data:{name:'x'}};
  const r=await h(req('bimtd_execute_csharp',args));assert.equal(r.result?.isError,false);assert.deepEqual(calls[0],['execute_csharp',args]);
  for(const bad of [{code:''},{code:'return 1;',mode:'unsafe'},{code:'return 1;',compileOnly:'false'},{code:'return 1;',assemblyPath:'C:\\x.dll'}])assert.equal((await h(req('bimtd_execute_csharp',bad))).error?.code,-32602);
});
test('posting requires named command but defaults to availability check',async()=>{
  const calls=[];const h=createProtocol({callBridge:async(...a)=>{calls.push(a);return {};}});
  assert.equal((await h(req('bimtd_post_command',{command:'Wall'}))).result?.isError,false);
  assert.deepEqual(calls[0],['post_command',{command:'Wall'}]);
  assert.equal((await h(req('bimtd_post_command',{command:'Wall',execute:'yes'}))).error?.code,-32602);
});
