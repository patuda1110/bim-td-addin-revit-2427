#!/usr/bin/env node
import { createProtocol } from './protocol.mjs';
import { createDesktopPresence } from './desktop-presence.mjs';
import { callBridge, MAX_BYTES } from './bridge.mjs';

const options = {};
for (let i = 2; i < process.argv.length; i++) {
  const flag = process.argv[i];
  if (flag === '--pid') {
    const n = Number(process.argv[++i]);
    if (!Number.isSafeInteger(n) || n <= 0) { console.error('PID không hợp lệ.'); process.exit(2); }
    options.pid = n;
  } else if (flag === '--runtime') {
    const dir = process.argv[++i];
    if (!dir) { console.error('Thiếu đường dẫn runtime.'); process.exit(2); }
    options.runtimeDir = dir;
  } else { console.error(`Tùy chọn không được hỗ trợ: ${flag}`); process.exit(2); }
}
const presence = createDesktopPresence(options);
const handle = createProtocol({ presence, callBridge: (op, args, context) => callBridge(op, args, { ...options, ...context }) });
const active = new Map();
const output = value => { if (value !== null) process.stdout.write(JSON.stringify(value) + '\n'); };
let pending = Buffer.alloc(0), discarding = false;
function line(data) {
  let message;
  try { message = JSON.parse(data.toString('utf8')); }
  catch { output({jsonrpc:'2.0', id:null, error:{code:-32700,message:'JSON không hợp lệ.'}}); return; }
  if (message === null || typeof message !== 'object' || Array.isArray(message) || message.jsonrpc !== '2.0' || typeof message.method !== 'string') {
    output({jsonrpc:'2.0',id:null,error:{code:-32600,message:'Yêu cầu JSON-RPC không hợp lệ.'}});return;
  }
  if (message?.method === 'notifications/cancelled' && !('id' in message)) {
    active.get(message.params?.requestId)?.abort(); return;
  }
  if (active.size >= 32) {
    if (message && 'id' in message) output({jsonrpc:'2.0',id:message.id,error:{code:-32000,message:'Có quá nhiều yêu cầu đang chờ.'}});
    return;
  }
  const controller = new AbortController();
  const id = message && !Array.isArray(message) ? message.id : undefined;
  if (id !== undefined && active.has(id)) { output({jsonrpc:'2.0',id,error:{code:-32600,message:'ID yêu cầu đang được dùng.'}}); return; }
  if (id !== undefined) active.set(id, controller);
  handle(message, {signal:controller.signal}).then(r => { if (!controller.signal.aborted) output(r); })
    .catch(() => output({jsonrpc:'2.0',id:id??null,error:{code:-32603,message:'Lỗi nội bộ bimTD.'}}))
    .finally(() => { if (id !== undefined) active.delete(id); });
}
process.stdin.on('data', chunk => {
  let start = 0;
  for (let i = 0; i < chunk.length; i++) {
    if (chunk[i] !== 10) continue;
    const part = chunk.subarray(start, i); start = i + 1;
    if (!discarding && pending.length + part.length <= MAX_BYTES) line(Buffer.concat([pending, part]));
    else if (!discarding) output({jsonrpc:'2.0',id:null,error:{code:-32600,message:'Thông điệp vượt quá 1 MiB.'}});
    pending = Buffer.alloc(0); discarding = false;
  }
  const rest = chunk.subarray(start);
  if (!discarding && pending.length + rest.length > MAX_BYTES) {
    output({jsonrpc:'2.0',id:null,error:{code:-32600,message:'Thông điệp vượt quá 1 MiB.'}});
    pending = Buffer.alloc(0); discarding = true;
  } else if (!discarding) pending = Buffer.concat([pending, rest]);
});
process.stdin.on('end', () => {
  presence.close();
  for (const c of active.values()) c.abort();
  if (pending.length && !discarding) output({jsonrpc:'2.0',id:null,error:{code:-32700,message:'Thông điệp chưa kết thúc bằng newline.'}});
});
process.stdout.on('error', () => process.exit(0));
