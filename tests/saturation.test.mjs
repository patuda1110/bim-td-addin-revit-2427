import test from 'node:test';
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
test('truthy JSON primitives cannot crash saturated stdio gateway',async t=>{
  const child=spawn(process.execPath,[fileURLToPath(new URL('../server/main.mjs',import.meta.url))],{windowsHide:true});
  t.after(()=>child.kill());let buffer='',stderr='';const responses=[];
  child.stderr.on('data',b=>stderr+=b);child.stdout.on('data',b=>{buffer+=b;let n;while((n=buffer.indexOf('\n'))>=0){responses.push(JSON.parse(buffer.slice(0,n)));buffer=buffer.slice(n+1);}});
  const batch=[];for(let id=1;id<=32;id++)batch.push(JSON.stringify({jsonrpc:'2.0',id,method:'ping'}));
  batch.push('42','"text"','true');child.stdin.write(batch.join('\n')+'\n');
  await new Promise(r=>setTimeout(r,300));
  assert.equal(child.exitCode,null,'gateway crashed: '+stderr);
  assert.equal(responses.filter(r=>r.error?.code===-32600).length,3);
});
