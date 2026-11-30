import test from 'node:test';
import assert from 'node:assert/strict';
async function protocol(callBridge = async () => ({ document: 'Sample' })) {
  const { createProtocol } = await import('../server/protocol.mjs');
  return createProtocol({ callBridge });
}
const req = (method, params = {}, id = 1) => ({ jsonrpc: '2.0', id, method, params });
test('bimTD identity and negotiated protocol', async () => {
  const h = await protocol();
  const r = await h(req('initialize', { protocolVersion: '2025-06-18' }));
  assert.equal(r.result.serverInfo.name, 'bim-td-revit');
  assert.equal(r.result.serverInfo.title, 'bimTD');
  assert.equal(r.result.protocolVersion, '2025-06-18');
  assert.deepEqual(r.result.capabilities, { tools: {} });
});
test('catalog has scoped and flexible tools; unknown tool cannot access bridge', async () => {
  const h = await protocol(() => { throw Error('Must not reach Revit'); });
  const r = await h(req('tools/list'));
  assert.deepEqual(r.result.tools.map(t => t.name), ['bimtd_status','bimtd_document','bimtd_levels','bimtd_selection','bimtd_floor_plans','bimtd_rename_floor_plans','bimtd_api_search','bimtd_api_member','bimtd_capabilities','bimtd_commands','bimtd_ribbon','bimtd_post_command','bimtd_execute_csharp']);
  assert.ok(r.result.tools.every(t => t.inputSchema.additionalProperties === false));
  assert.ok(r.result.tools.filter(t=>!['bimtd_rename_floor_plans','bimtd_post_command','bimtd_execute_csharp'].includes(t.name)).every(t=>t.annotations.readOnlyHint));
  assert.equal((await h(req('tools/call', { name: 'delete', arguments: {} }))).error.code, -32602);
});
test('selection limit validation and exact forwarding', async () => {
  const calls = []; const h = await protocol(async (...args) => { calls.push(args); return { elements: [] }; });
  for (const limit of [0,501,1.5,'20']) assert.equal((await h(req('tools/call', {name:'bimtd_selection',arguments:{limit}}))).error.code,-32602);
  const r = await h(req('tools/call', { name:'bimtd_selection',arguments:{limit:7} }));
  assert.equal(r.result.isError,false); assert.deepEqual(calls,[['selection',{limit:7}]]);
});
test('disconnected model is an error, not invented data', async () => {
  const h = await protocol(async () => { throw Error('bimTD chưa kết nối.'); });
  const r = await h(req('tools/call',{name:'bimtd_document',arguments:{}}));
  assert.equal(r.result.isError,true); assert.match(r.result.content[0].text,/chưa kết nối/);
});
test('notifications silent, invalid JSON-RPC and arguments rejected', async () => {
  const h = await protocol();
  assert.equal(await h({jsonrpc:'2.0',method:'notifications/initialized'}),null);
  assert.equal(await h({jsonrpc:'2.0',method:'notifications/cancelled',params:{requestId:1}}),null);
  assert.equal((await h([])).error.code,-32600);
  assert.equal((await h(req('execute'))).error.code,-32601);
  assert.equal((await h({id:1,method:'ping'})).error.code,-32600);
  assert.equal((await h(req('tools/call',{name:'bimtd_document',arguments:{code:'x'}}))).error.code,-32602);
});
