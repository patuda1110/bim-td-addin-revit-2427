import net from 'node:net';
import { readdir, readFile, stat } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { randomUUID } from 'node:crypto';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';

export const MAX_BYTES = 1024 * 1024;
export const windowsPowerShell = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'WindowsPowerShell', 'v1.0', 'powershell.exe');
const legacyRuntimeDir = fileURLToPath(new URL('../runtime/', import.meta.url));
export const defaultRuntimeDir = process.env.BIMTD_RUNTIME_DIR ||
  (process.env.LOCALAPPDATA ? path.join(process.env.LOCALAPPDATA, 'bimTD', 'runtime') : legacyRuntimeDir);
function alive(pid) { try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; } }
export async function readProcessStart(pid) {
  if (!Number.isSafeInteger(pid) || pid <= 0) return null;
  if (process.platform !== 'win32') return null;
  try {
    const command = `[Diagnostics.Process]::GetProcessById(${pid}).StartTime.ToUniversalTime().ToString('o')`;
    const {stdout} = await promisify(execFile)(windowsPowerShell,['-NoProfile','-NonInteractive','-Command',command],{windowsHide:true,timeout:5000,maxBuffer:8192});
    return stdout.trim();
  } catch { return null; }
}
function valid(e) {
  return e && e.protocol === 1 && Number.isInteger(e.pid) && e.pid > 0 &&
    Number.isInteger(e.port) && e.port > 0 && e.port < 65536 &&
    /^202[2-7]$/.test(e.year) && /^[a-f0-9]{64}$/i.test(e.token) &&
    typeof e.session === 'string' && e.session.length > 0 && e.session.length <= 128 &&
    typeof e.processStartedUtc === 'string' && Number.isFinite(Date.parse(e.processStartedUtc));
}
async function readEndpoints(runtimeDir, pid, isAlive, getStart) {
  let names;
  try { names = await readdir(runtimeDir); } catch (e) {
    if (e.code === 'ENOENT') return [];
    throw Error('Không đọc được thư mục kết nối bimTD của tài khoản Windows hiện tại.');
  }
  const endpoints = [];
  for (const name of names.filter(n => /^revit-\d+\.json$/.test(n))) {
    try {
      const file = path.join(runtimeDir, name);
      if ((await stat(file)).size > 8192) continue;
      const e = JSON.parse(await readFile(file, 'utf8'));
      if (valid(e) && name === `revit-${e.pid}.json` && isAlive(e.pid) && (pid === undefined || e.pid === pid)) {
        const actualStart = await getStart(e.pid);
        if (actualStart && Date.parse(actualStart) === Date.parse(e.processStartedUtc)) endpoints.push(e);
      }
    } catch { /* Incomplete or stale discovery files are not usable endpoints. */ }
  }
  return endpoints;
}
export async function discoverEndpoint({ runtimeDir, pid, isAlive = alive, getStart = readProcessStart } = {}) {
  let endpoints = await readEndpoints(runtimeDir ?? defaultRuntimeDir, pid, isAlive, getStart);
  if (!endpoints.length && runtimeDir === undefined && defaultRuntimeDir !== legacyRuntimeDir)
    endpoints = await readEndpoints(legacyRuntimeDir, pid, isAlive, getStart);
  if (!endpoints.length) throw Error('bimTD chưa kết nối với Revit đích. Trong tab bimTD, mở MCP Server rồi bấm Start Server.');
  if (endpoints.length > 1) throw Error('Có nhiều Revit đang kết nối. Khởi chạy server với --pid <PID> để chọn đúng phiên.');
  return endpoints[0];
}
export async function callBridge(operation, args = {}, options = {}) {
  const endpoint = await discoverEndpoint(options);
  if ((['floor_plans','rename_floor_plans'].includes(operation) && !['0.2.0','0.3.0'].includes(endpoint.version)) ||
      (['capabilities','commands','ribbon','post_command','execute_csharp'].includes(operation) && endpoint.version !== '0.3.0')) throw Error('Revit đang nạp bimTD cũ. Lưu công việc, khởi động lại Revit rồi mở MCP Server và bấm Start Server để dùng công cụ mới.');
  const timeoutMs = options.timeoutMs ?? 30000;
  const id = randomUUID();
  const request = { id, token: endpoint.token, session: endpoint.session, operation,
    limit: args.limit ?? 100, deadlineUnixMs: Date.now() + Math.min(timeoutMs - 10, 25000) };
  if(operation==='floor_plans')Object.assign(request,{offset:args.offset??0,limit:args.limit??200});
  if(operation==='rename_floor_plans') Object.assign(request,{documentKey:args.documentKey,changes:args.changes,dryRun:args.dryRun??true});
  if(operation==='commands'||operation==='ribbon')Object.assign(request,{query:args.query??'',offset:args.offset??0,limit:args.limit??50});
  if(operation==='post_command')Object.assign(request,{command:args.command,documentKey:args.documentKey,execute:args.execute??false});
  if(operation==='execute_csharp')Object.assign(request,{code:args.code,members:args.members??'',dataJson:JSON.stringify(args.data??{}),mode:args.mode??'transaction',compileOnly:args.compileOnly??true,documentKey:args.documentKey,transactionName:args.transactionName});
  const mayMutate=operation==='rename_floor_plans'&&args.dryRun===false||operation==='post_command'&&args.execute===true||operation==='execute_csharp'&&args.compileOnly===false;
  return new Promise((resolve, reject) => {
    const transportError = text => Error(mayMutate ? text+' Tác động chưa xác định đầy đủ. Đọc lại trạng thái trước khi thao tác tiếp; không tự gửi lại lệnh.' : text);
    let settled = false, size = 0, chunks = [];
    const socket = new net.Socket();
    const finish = (error, value) => {
      if (settled) return;
      settled = true; clearTimeout(timer); options.signal?.removeEventListener('abort', abort);
      socket.destroy(); error ? reject(error) : resolve(value);
    };
    const abort = () => finish(transportError('Yêu cầu bimTD đã hủy.'));
    const timer = setTimeout(() => finish(transportError(mayMutate ? 'Hết thời hạn chờ Revit.' : 'Hết thời hạn chờ Revit. Đóng hộp thoại đang chặn rồi thử lại.')), timeoutMs);
    if (options.signal?.aborted) { abort(); return; }
    options.signal?.addEventListener('abort', abort, { once: true });
    socket.on('error', () => finish(transportError('Không liên lạc được Revit. Kiểm tra trạng thái server trong bimTD > About > MCP Server.')));
    socket.on('end', () => { if (!settled) finish(transportError('Revit đóng kết nối trước khi trả kết quả.')); });
    socket.on('data', chunk => {
      size += chunk.length;
      if (size > MAX_BYTES) { finish(Error('Phản hồi Revit vượt quá 1 MiB. Giảm số đối tượng được chọn.')); return; }
      chunks.push(chunk);
      if (chunk.includes(10)) {
        try {
          const line = Buffer.concat(chunks).toString('utf8').split('\n')[0];
          const response = JSON.parse(line);
          if (response.id !== id) throw Error('ID phản hồi không khớp yêu cầu.');
          if (response.ok !== true) { finish(Error(response.error?.message || 'Revit không thực hiện được yêu cầu.'));return; }
          if (!response.result?.connection || response.result.connection.pid !== endpoint.pid ||
              response.result.connection.year !== endpoint.year || response.result.connection.processStartedUtc !== endpoint.processStartedUtc || response.result.connection.session !== endpoint.session) {
            throw Error('Danh tính phiên Revit đã thay đổi. Kết nối lại đúng phiên.');
          }
          finish(null, response.result);
        } catch (e) { finish(transportError(e.message)); }
      }
    });
    socket.connect(endpoint.port, '127.0.0.1', () => socket.write(JSON.stringify(request) + '\n'));
  });
}
