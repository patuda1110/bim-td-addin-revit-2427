import assert from 'node:assert/strict';
import { once } from 'node:events';
import net from 'node:net';
import { test } from 'node:test';
import { setTimeout as delay } from 'node:timers/promises';
import { createDesktopPresence } from '../server/desktop-presence.mjs';
import { createProtocol } from '../server/protocol.mjs';

test('desktop presence starts after initialization and closes with the client', async () => {
  const server = net.createServer();
  server.listen(0,'127.0.0.1');
  await once(server,'listening');
  const endpoint = { desktopPresence:true, port:server.address().port, token:'qa', session:'qa-session' };
  let discoveries = 0;
  const presence = createDesktopPresence({}, { parent:async () => 'claude-desktop', hint:'claude-desktop',
    discover:async () => { discoveries++; return endpoint; } });
  const handle=createProtocol({presence});
  try {
    const handshake=await handle({jsonrpc:'2.0',method:'initialize',id:1,params:{clientInfo:{name:'claude-ai'}}});
    assert.ok(handshake.result);
    assert.equal(discoveries,0);
    const accepted=once(server,'connection');
    await handle({jsonrpc:'2.0',method:'notifications/initialized'});
    const [peer]=await accepted;
    const [bytes]=await once(peer,'data');
    const msg=JSON.parse(bytes);
    assert.equal(msg.operation,'desktop_session');
    assert.equal(msg.desktopClient,'claude-desktop');
    assert.equal(msg.token,'qa');
    peer.write(JSON.stringify({id:msg.id,ok:true,result:{connection:{session:endpoint.session}}})+'\n');
    peer.on('error', error => assert.equal(error.code, 'ECONNRESET'));
    const closed=new Promise(resolve => peer.once('close',resolve));
    presence.close();
    await closed;
    assert.equal(discoveries,1);
  } finally { presence.close(); server.close(); }
});

for (const client of ['codex','claude','antigravity']) for (const channel of ['cli','vscode']) {
  test(client+' '+channel+' is attributed to its own live session', async () => {
    const server=net.createServer();
    server.listen(0,'127.0.0.1');
    await once(server,'listening');
    const presence=createDesktopPresence({}, {parent:async()=>client+'-'+channel,hint:client+'-desktop',
      discover:async()=>({desktopPresence:true,port:server.address().port,token:'qa',session:'test'})});
    try {
      const accepted=once(server,'connection');
      presence.initialize({name:client+'-mcp-client'});
      await presence.initialized();
      const [peer]=await accepted;
      const [bytes]=await once(peer,'data');
      assert.equal(JSON.parse(bytes).desktopClient,client+'-'+channel);
      peer.destroy();
    } finally { presence.close(); server.close(); }
  });
}

test('CLI probes and notifications without initialization do not mark a desktop connected',async () => {
  let calls=0;
  const presence=createDesktopPresence({}, {parent:async () => '',hint:'codex-desktop',
    discover:async () => { calls++; throw Error('unexpected'); }});
  await presence.initialized();
  presence.initialize({name:'codex-mcp-client'});
  await presence.initialized();
  await delay(15);
  presence.close();
  assert.equal(calls,0);
});
