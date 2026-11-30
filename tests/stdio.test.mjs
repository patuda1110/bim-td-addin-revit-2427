import test from 'node:test';
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {once} from 'node:events';
import {fileURLToPath} from 'node:url';

test('actual stdio process handles split frames, malformed JSON and notifications',async t=>{
  const child=spawn(process.execPath,[fileURLToPath(new URL('../server/main.mjs',import.meta.url))],{windowsHide:true});
  t.after(()=>child.kill());let stderr='',buffer='';const messages=[], waiters=[];
  child.stderr.on('data',b=>stderr+=b);child.stdout.on('data',b=>{
    buffer+=b.toString();let n;while((n=buffer.indexOf('\n'))>=0){messages.push(JSON.parse(buffer.slice(0,n)));buffer=buffer.slice(n+1);waiters.shift()?.();}
  });
  const next=async()=>{if(!messages.length)await new Promise((resolve,reject)=>{const timer=setTimeout(()=>reject(Error('stdio timeout '+stderr)),3000);waiters.push(()=>{clearTimeout(timer);resolve();});});return messages.shift();};
  child.stdin.write('{"jsonrpc":"2.0","id":1,"method":"ini');
  child.stdin.write('tialize","params":{"protocolVersion":"2024-11-05"}}\n');
  assert.equal((await next()).result.serverInfo.name,'bim-td-revit');
  child.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\nnot json\n');
  assert.equal((await next()).error.code,-32700);
  child.stdin.write('{"jsonrpc":"2.0","id":2,"method":"tools/list"}\n');
  assert.equal((await next()).result.tools.length,13);
  child.stdin.end();await once(child,'exit');assert.equal(stderr,'');
});
