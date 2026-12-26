import test from 'node:test';
import assert from 'node:assert/strict';
import net from 'node:net';
import {mkdtemp,writeFile,rm,mkdir,copyFile} from 'node:fs/promises';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {pathToFileURL} from 'node:url';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {once} from 'node:events';
async function fixture(t,handler) {
  const runtimeDir=await mkdtemp(path.join(tmpdir(),'bimtd-test-')); const sockets=new Set();
  const server=net.createServer(s=>{sockets.add(s);s.on('close',()=>sockets.delete(s));let b='';s.on('data',d=>{b+=d.toString();if(b.includes('\n'))handler(s,JSON.parse(b.split('\n')[0]));});});
  server.listen(0,'127.0.0.1');await once(server,'listening');
  t.after(async()=>{for(const s of sockets)s.destroy();server.close();await rm(runtimeDir,{recursive:true,force:true});});
  const {readProcessStart}=await import('../server/bridge.mjs');
  const endpoint={protocol:1,version:'0.3.0',pid:process.pid,processStartedUtc:await readProcessStart(process.pid),year:'2023',session:'one',token:'a'.repeat(64),port:server.address().port};
  await writeFile(path.join(runtimeDir,`revit-${process.pid}.json`),JSON.stringify(endpoint));return {runtimeDir,endpoint};
}
test('desktop clients rediscover a hot-updated engine and read the document without reinitializing', {timeout:20000}, async t=>{
  const {callBridge}=await import('../server/bridge.mjs');
  const {createDesktopPresence}=await import('../server/desktop-presence.mjs');
  const oldPeers=new Set(), newClients=new Set();
  const respond=(socket,request,ep)=>{
    assert.equal(request.session,ep.session);
    assert.equal(request.token,ep.token);
    const {pid,session,year,processStartedUtc}=ep;
    const reply=JSON.stringify({id:request.id,ok:true,result:{connection:{pid,session,year,processStartedUtc}}})+'\n';
    if (request.operation==='desktop_session'){
      if (session==='one') oldPeers.add(socket);
      else newClients.add(request.desktopClient);
      socket.write(reply);
    } else {
      assert.equal(request.operation,'document');
      socket.end(reply);
    }
  };
  const old=await fixture(t,(socket,request)=>respond(socket,request,old.endpoint));
  const next=await fixture(t,(socket,request)=>respond(socket,request,next.endpoint));
  Object.assign(next.endpoint,{session:'two',token:'b'.repeat(64),desktopPresence:true});
  const file=path.join(old.runtimeDir,'revit-'+process.pid+'.json');
  await writeFile(file,JSON.stringify({...old.endpoint,desktopPresence:true}));
  const options={runtimeDir:old.runtimeDir,getStart:()=>old.endpoint.processStartedUtc};
  for (const name of ['antigravity-desktop','claude-desktop','codex-desktop']){
    const presence=createDesktopPresence(options,{parent:async()=>name,hint:name,retryMs:20});
    t.after(()=>presence.close());
    presence.initialize({name});
    await presence.initialized();
  }
  const waitForAgents=async set=>{
    for(let i=0;i<200 && set.size<3;i++) await new Promise(resolve=>setTimeout(resolve,20));
    assert.equal(set.size,3);
  };
  await waitForAgents(oldPeers);
  await writeFile(file,JSON.stringify(next.endpoint));
  for (const socket of oldPeers) socket.end();
  await waitForAgents(newClients);
  assert.deepEqual([...newClients].sort(),['antigravity-desktop','claude-desktop','codex-desktop']);
  assert.equal((await callBridge('document',{},options)).connection.session,'two');
});

test('authenticated TCP request returns actual peer data',async t=>{
  let captured; const f=await fixture(t,(s,r)=>{captured=r;s.end(JSON.stringify({id:r.id,ok:true,result:{title:'TCP document',connection:{pid:f.endpoint.pid,session:f.endpoint.session,year:f.endpoint.year,processStartedUtc:f.endpoint.processStartedUtc}}})+'\n');});
  const {callBridge}=await import('../server/bridge.mjs');const r=await callBridge('document',{}, {runtimeDir:f.runtimeDir});
  assert.equal(r.title,'TCP document');assert.equal(captured.token,f.endpoint.token);assert.equal(captured.session,'one');assert.equal(captured.operation,'document');
});
test('a separately installed desktop client finds Revit in the Windows user profile with an empty PATH', {skip:process.platform !== 'win32'}, async t => {
  const f = await fixture(t, (socket, request) => {
    assert.equal(request.token, f.endpoint.token);
    const {pid,session,year,processStartedUtc} = f.endpoint;
    socket.end(JSON.stringify({id:request.id,ok:true,result:{title:'Office QA',connection:{pid,session,year,processStartedUtc}}}) + '\n');
  });
  const profile = path.join(f.runtimeDir, 'user profile');
  const discovery = path.join(profile, 'bimTD', 'runtime');
  const client = path.join(f.runtimeDir, 'separate client installation');
  await mkdir(discovery, {recursive:true});
  await mkdir(client);
  await copyFile(new URL('../server/bridge.mjs',import.meta.url), path.join(client,'bridge.mjs'));
  await writeFile(path.join(discovery,`revit-${f.endpoint.pid}.json`), JSON.stringify(f.endpoint));
  const url = pathToFileURL(path.join(client, 'bridge.mjs')).href;
  const code = `import {callBridge} from ${JSON.stringify(url)}; console.log((await callBridge('document')).title)`;
  const env = {...process.env, LOCALAPPDATA:profile, BIMTD_RUNTIME_DIR:''};
  for (const key of Object.keys(env)) if (key.toLowerCase() === 'path') env[key] = '';
  const result = await promisify(execFile)(process.execPath, ['--input-type=module','-e',code], {env,windowsHide:true,timeout:15000});
  assert.equal(result.stdout.trim(), 'Office QA');
});
test('write transport loss reports unknown outcome and missing dryRun defaults true',async t=>{
  const f=await fixture(t,s=>s.end());
  const {callBridge}=await import('../server/bridge.mjs');
  await assert.rejects(callBridge('rename_floor_plans',{documentKey:'x',changes:[],dryRun:false},{runtimeDir:f.runtimeDir}),/chưa xác định.*Đọc lại/);
  let observed;
  const preview=await fixture(t,(s,r)=>{observed=r;s.end(JSON.stringify({id:r.id,ok:true,result:{connection:{pid:preview.endpoint.pid,year:'2023',session:'one',processStartedUtc:preview.endpoint.processStartedUtc}}})+'\n');});
  await callBridge('rename_floor_plans',{documentKey:'x',changes:[]},{runtimeDir:preview.runtimeDir});
  assert.equal(observed.dryRun,true);
});
test('ambiguous live endpoints require PID, stale or corrupt endpoints ignored',async t=>{
  const f=await fixture(t,()=>{});await writeFile(path.join(f.runtimeDir,'revit-999999.json'),JSON.stringify({...f.endpoint,pid:999999}));
  const {discoverEndpoint}=await import('../server/bridge.mjs');
  await assert.rejects(discoverEndpoint({runtimeDir:f.runtimeDir,isAlive:()=>true,getStart:()=>f.endpoint.processStartedUtc}),/nhiều|Nhiều/);
  assert.equal((await discoverEndpoint({runtimeDir:f.runtimeDir,pid:process.pid})).pid,process.pid);
  await writeFile(path.join(f.runtimeDir,'revit-corrupt.json'),'{');
  assert.equal((await discoverEndpoint({runtimeDir:f.runtimeDir})).pid,process.pid);
});
test('stale process start is excluded and success without identity is rejected',async t=>{
  const f=await fixture(t,(s,r)=>s.end(JSON.stringify({id:r.id,ok:true,result:{title:'Unverified'}})+'\n'));
  const {discoverEndpoint,callBridge}=await import('../server/bridge.mjs');
  await assert.rejects(discoverEndpoint({runtimeDir:f.runtimeDir,getStart:()=>new Date(0).toISOString()}),/chưa|Chưa/);
  await assert.rejects(callBridge('document',{}, {runtimeDir:f.runtimeDir}),/danh tính|Danh tính/);
});
test('wrong response ID rejected and silent peer times out',async t=>{
  const f=await fixture(t,(s,r)=>s.end(JSON.stringify({id:'wrong',ok:true,result:{}})+'\n'));
  const {callBridge}=await import('../server/bridge.mjs');
  await assert.rejects(callBridge('document',{}, {runtimeDir:f.runtimeDir}),/khớp|ID/);
  const silent=await fixture(t,()=>{});
  await assert.rejects(callBridge('document',{}, {runtimeDir:silent.runtimeDir,timeoutMs:80}),/hạn|timeout/i);
});
test('explicit disconnection and authentication errors',async t=>{
  const f=await fixture(t,(s,r)=>s.end(JSON.stringify({id:r.id,ok:false,error:{code:'AUTH',message:'Không được phép'}})+'\n'));
  const {callBridge}=await import('../server/bridge.mjs');
  await assert.rejects(callBridge('document',{}, {runtimeDir:f.runtimeDir}),/Không được phép/);
  await assert.rejects(callBridge('status',{}, {runtimeDir:path.join(f.runtimeDir,'missing')}),/chưa|Chưa/);
});
