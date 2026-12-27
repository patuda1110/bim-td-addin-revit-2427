import fs from 'node:fs';
import { isSea } from 'node:sea';
import path from 'node:path';
import { randomUUID } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const name = 'bim-td-revit';
const clientKey = 'BIMTD_MCP_CLIENT';
const isFile = file => fs.statSync(file, { throwIfNoEntry: false })?.isFile();
const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const samePath = (a, b) => typeof a === 'string' && typeof b === 'string' &&
  (a === b || (path.isAbsolute(a) && path.isAbsolute(b) && path.relative(a, b) === ''));
const serverArgs = (command, server) => samePath(command,server) ? [] : [server];
const sameArgs = (args,command,server) => samePath(command,server)
  ? args == null || (Array.isArray(args) && args.length === 0)
  : args?.length === 1 && samePath(args[0],server);
const runtimeFolder = () => path.join(process.env.LOCALAPPDATA, 'bimTD', 'runtime');
const backupName = file => file + '.bimTD-' + randomUUID() + '.bak';

export function claudeConfigPaths(env) {
  const packaged = path.join(env.LOCALAPPDATA, 'Packages', 'Claude_pzs8sxrjxfjjc');
  const conventional = path.join(env.APPDATA, 'Claude', 'claude_desktop_config.json');
  const redirected = path.join(packaged, 'LocalCache', 'Roaming', 'Claude', 'claude_desktop_config.json');
  const existing = [redirected, conventional].filter(isFile);
  return existing.length ? existing : [fs.existsSync(packaged) ? redirected : conventional];
}

export function claudeConfigPath(env) { return claudeConfigPaths(env)[0]; }

function repairRawWindowsPaths(source) {
  // Match whole strings so an escaped quote or a property name cannot become a path value.
  return source.replace(/"(?:[^"\\\r\n]|\\[^\r\n])*"(\s*:)?/g, (token, property) => {
    if (property || !/^"[A-Za-z]:\\/.test(token)) return token;
    const value = token.slice(1, -1);
    if (/["<>|?*/\x00-\x1f]/.test(value) || value.slice(2).includes(':') ||
        /\\\\|\\u[\da-fA-F]{4}/.test(value)) return token;
    try {
      JSON.parse(token);
      return token;
    } catch {
      return JSON.stringify(value);
    }
  });
}

export function antigravityConfigPaths(env) {
  const home = path.join(env.USERPROFILE, '.gemini');
  const current = path.join(home, 'config', 'mcp_config.json');
  const legacy = path.join(home, 'antigravity', 'mcp_config.json');
  return isFile(legacy) ? [current, legacy] : [current];
}

export function configureClaude(file, command, server, runtimeDir, inspectOnly = false) {
  return configureJson(file, command, server, runtimeDir, inspectOnly, 'claude-desktop');
}

export function configureJson(file, command, server, runtimeDir, inspectOnly, clientId) {
  const previous = isFile(file) ? fs.readFileSync(file, 'utf8') : null;
  const source = previous?.replace(/^\uFEFF/, '') ?? '{}';
  const parse = text => JSON.parse(text, (_key, value, context) => {
    if (typeof value === 'number' && typeof JSON.rawJSON === 'function') return JSON.rawJSON(context.source);
    return value;
  });
  let doc;
  let repaired = false;
  try {
    doc = parse(source);
  } catch {
    const candidate = repairRawWindowsPaths(source);
    try {
      doc = parse(candidate);
      repaired = true;
    } catch {
      throw Error('Kiểm tra cú pháp JSON của tệp ' + file);
    }
  }
  if (!isObject(doc)) throw Error('Cấu hình MCP phải là một đối tượng JSON.');
  if (doc.mcpServers === undefined) doc.mcpServers = {};
  if (!isObject(doc.mcpServers)) throw Error('Mục mcpServers trong cấu hình MCP không hợp lệ.');
  if (inspectOnly && !Object.hasOwn(doc.mcpServers, name)) return repaired ? "Needs update" : "Not set up";
  const current = doc.mcpServers[name] ?? {};
  if (!isObject(current) || (current.env !== undefined && !isObject(current.env))) throw Error('Mục bimTD trong cấu hình MCP không hợp lệ.');
  const env = { ...current.env, [clientKey]: clientId };
  if (runtimeDir) env.BIMTD_RUNTIME_DIR = runtimeDir;
  if (!repaired && samePath(current.command, command) && sameArgs(current.args, command, server) &&
      current.env?.[clientKey] === clientId && (!runtimeDir || samePath(current.env.BIMTD_RUNTIME_DIR, runtimeDir) ||
        (inspectOnly && !current.env.BIMTD_RUNTIME_DIR && samePath(process.env.BIMTD_RUNTIME_DIR || runtimeFolder(), runtimeDir)))) return inspectOnly ? "Installed" : undefined;
  if (inspectOnly) return "Needs update";
  doc.mcpServers[name] = { ...current, command, args: serverArgs(command, server), env };
  const next = JSON.stringify(doc, null, 2) + '\n';
  fs.mkdirSync(path.dirname(file), { recursive: true });
  const temporary = file + '.' + randomUUID() + '.tmp';
  try {
    fs.writeFileSync(temporary, next, { flag: 'wx' });
    if (previous === null) {
      fs.copyFileSync(temporary, file, fs.constants.COPYFILE_EXCL);
      return;
    }
    if (fs.readFileSync(file, 'utf8') !== previous) throw Error('Ứng dụng vừa thay đổi cấu hình. Hãy chạy lại.');
    const backup = backupName(file);
    fs.copyFileSync(file, backup, fs.constants.COPYFILE_EXCL);
    fs.renameSync(temporary, file);
    return backup;
  } finally {
    fs.rmSync(temporary, { force: true });
  }
}

function* codexCommands() {
  // Desktop stages a user-runnable CLI outside the protected WindowsApps directory.
  const bin = path.join(process.env.LOCALAPPDATA, 'OpenAI', 'Codex', 'bin');
  let builds = [];
  try {
    builds = fs.readdirSync(bin).filter(id => /^[0-9a-f]{16,64}$/i.test(id))
      .map(id => path.join(bin, id, 'codex.exe')).filter(isFile)
      .map(file => ({ file, time: fs.statSync(file).mtimeMs }));
  } catch { /* Desktop may not be installed. */ }
  for (const {file} of builds.sort((a,b) => b.time-a.time)) yield [file];

  // The packaged server can run the native npm CLI even without node.exe on Revit's PATH.
  const npmRoot = path.join(process.env.APPDATA, 'npm', 'node_modules', '@openai');
  const arch = process.arch === 'arm64' ? 'aarch64' : 'x86_64';
  for (const root of [path.join(npmRoot,'codex','node_modules','@openai'),npmRoot]) {
    const native = path.join(root,'codex-win32-'+process.arch,'vendor',arch+'-pc-windows-msvc','bin','codex.exe');
    if (isFile(native)) yield [native];
  }

  const find = spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', [
    '[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)',
    'Get-Command codex.exe -All -ErrorAction SilentlyContinue | ForEach-Object { $_.Source }',
    '$shim = Get-Command codex.cmd -ErrorAction SilentlyContinue',
    'if ($shim) { Join-Path (Split-Path $shim.Source) "node_modules\\@openai\\codex\\bin\\codex.js" }',
    '$app = Get-AppxPackage -Name "OpenAI.Codex" -ErrorAction SilentlyContinue',
    'foreach ($package in $app) { foreach ($part in "app\\resources\\codex.exe","resources\\codex.exe") { Join-Path $package.InstallLocation $part } }',
  ].join('\n')], { encoding: 'utf8', windowsHide: true, timeout: 15000 });
  const npmCli = path.join(npmRoot, 'codex', 'bin', 'codex.js');
  const paths = new Set([...(find.stdout || '').split(/\r?\n/), npmCli]);
  for (const file of paths) {
    if (!file || !path.isAbsolute(file) || !isFile(file)) continue;
    yield file.toLowerCase().endsWith('.js') ? [isSea() ? 'node.exe' : process.execPath, file] : [file];
  }
}

function codexConfigDirectory() {
  return path.resolve(process.env.CODEX_HOME || path.join(process.env.USERPROFILE, '.codex'));
}

function configureCodex(command, server, inspectOnly = false) {
  const directory = codexConfigDirectory();
  if (!inspectOnly) fs.mkdirSync(directory, { recursive: true });
  const file = path.join(directory, 'config.toml');
  if (inspectOnly && !isFile(file)) return "Not set up";
  const run = (cli, args) => spawnSync(cli[0], [...cli.slice(1), 'mcp', ...args], {
    env: { ...process.env, CODEX_HOME: directory }, encoding: 'utf8', windowsHide: true, maxBuffer: 8 * 1024 * 1024, timeout: 30000,
  });
  // Probe read-only. Never retry a configuration write with a different executable.
  let cli, previous, launchError;
  for (const candidate of codexCommands()) {
    const result = run(candidate, ['list', '--json']);
    if (result.error) {
      launchError = result.error.code;
      if (['EPERM','EACCES','ENOENT','ENOEXEC','EINVAL','UNKNOWN'].includes(launchError)) continue;
      throw Error('Could not read the Codex MCP list (' + launchError + ').');
    }
    if (result.status !== 0) throw Error('Codex mcp list failed. Check ' + file + ' in Codex.');
    let list;
    try { list = JSON.parse(result.stdout); } catch { /* Never echo configuration values. */ }
    if (!Array.isArray(list)) throw Error('Invalid response from Codex mcp list.');
    cli = candidate;
    previous = list.find(item => item.name === name);
    break;
  }
  if (!cli) {
    if (launchError) throw Error('Windows could not launch the Codex CLI (' + launchError + '). Open Codex once and retry.');
    throw Error('Open Settings > MCP servers in Codex and configure STDIO ' + name +
      '\nCommand: ' + command + '\nArgs: ' + serverArgs(command,server).join(' ') + '\nEnvironment: ' + clientKey + '=codex-desktop');
  }
  const registeredCommand = args => {
    const result = run(cli, args);
    if (result.error || result.status !== 0) throw Error('Codex mcp ' + args[0] + ' failed. Check ' + file + ' in Codex.');
    return result.stdout;
  };
  const transport = previous?.transport;
  const same = value => value?.type === 'stdio' && samePath(value.command, command) && sameArgs(value.args, command, server) && value.env?.[clientKey] === 'codex-desktop' &&
    samePath(value.env?.BIMTD_RUNTIME_DIR || process.env.BIMTD_RUNTIME_DIR || runtimeFolder(), runtimeFolder());
  const installed = previous?.enabled && same(transport);
  if (inspectOnly) return installed ? "Installed" : previous ? "Needs update" : "Not set up";
  if (installed) return { file };
  if (previous && (previous.enabled === false || previous.enabled_tools || previous.disabled_tools ||
    previous.tool_timeout_sec || previous.startup_timeout_sec || transport?.type !== 'stdio' ||
    transport?.env_vars?.length || transport?.cwd || Object.keys(transport?.env ?? {}).some(key => key !== clientKey && key !== 'BIMTD_RUNTIME_DIR'))) {
    throw Error('Mục bimTD hiện có tùy chỉnh. Trong Settings > MCP servers của Codex, cập nhật ba trường sau và giữ các tùy chỉnh khác.' +
      '\nCommand: ' + command + '\nArgs: ' + serverArgs(command,server).join(' ') + '\nEnvironment: ' + clientKey + '=codex-desktop');
  }
  const backup = isFile(file) ? backupName(file) : null;
  if (backup) fs.copyFileSync(file, backup, fs.constants.COPYFILE_EXCL);
  if (backup) console.log('Bản sao: ' + backup);
  registeredCommand(['add', name, '--env', clientKey + '=codex-desktop', '--env', 'BIMTD_RUNTIME_DIR=' + runtimeFolder(), '--', command, ...serverArgs(command,server)]);
  const registered = JSON.parse(registeredCommand(['get', name, '--json']));
  if (!registered.enabled || !same(registered.transport)) throw Error('Không xác nhận được cấu hình bimTD trong Codex.');
  return { file };
}

export function main() {
  if (Number(process.versions.node.split('.')[0]) < 22) throw Error('MCP setup requires Node.js 22 or later.');
  const inspectOnly = process.argv[2] === 'status';
  const client = (process.argv[inspectOnly ? 3 : 2] ?? '').toLowerCase();
  const server = isSea() ? process.execPath : fileURLToPath(new URL('../bimTD-MCP.exe', import.meta.url));
  if (client === 'migrate' && !inspectOnly) {
    // Keep existing Claude auto-setup. Update the other agents only if bimTD is registered.
    const failures=[];
    for (const key of ['claude','antigravity','codex']) {
      try {
        if (key === 'codex') {
          const file=path.join(codexConfigDirectory(),'config.toml');
          if (isFile(file) && fs.readFileSync(file,'utf8').includes(name)) {
            const state=configureCodex(server,server,true);
            if (state==='Needs update') configureCodex(server,server);
          }
          continue;
        }
        const files=key==='claude' ? claudeConfigPaths(process.env) : antigravityConfigPaths(process.env);
        for (const file of files) {
          if (key!=='claude' && !(isFile(file) && fs.readFileSync(file,'utf8').includes(name))) continue;
          configureJson(file,server,server,runtimeFolder(),false,key+'-desktop');
        }
      } catch (error) { failures.push(key+': '+error.message); }
    }
    if (failures.length) throw Error(failures.join('\n'));
    return;
  }
  if (!isFile(server)) throw Error('Không tìm thấy máy chủ MCP: ' + server);
  const report = (state, file) => console.log(process.argv[4] === '--locations' ? [state, server, file].join('\n') : state);
  if (client === 'claude' || client === 'antigravity') {
    const files = client === 'claude' ? claudeConfigPaths(process.env) : antigravityConfigPaths(process.env);
    const app = client === 'claude' ? 'Claude Desktop' : 'Antigravity';
    const states = files.map(file => configureJson(file, server, server, runtimeFolder(), true, client + '-desktop'));
    if (inspectOnly) {
      const pending = states.findIndex(state => state !== 'Installed');
      report(pending < 0 ? 'Installed' : states[pending], files[Math.max(0, pending)]);
      return;
    }
    for (const file of files) {
      const backup = configureJson(file, server, server, runtimeFolder(), false, client + '-desktop');
      if (backup) console.log('Bản sao: ' + backup);
      console.log('Đã kiểm tra cấu hình ' + app + ': ' + file);
    }
  } else if (client === 'codex') {
    const result = configureCodex(server, server, inspectOnly);
    if (inspectOnly) { report(result, path.join(codexConfigDirectory(), 'config.toml')); return; }
    const { file } = result;
    console.log('Đã kiểm tra cấu hình Codex: ' + file);
  } else throw Error('Chọn Claude, Codex hoặc Antigravity.');
}

if (!isSea() && process.argv[1] && path.relative(process.argv[1], fileURLToPath(import.meta.url)) === '') {
  try { main(); } catch (error) { console.error(error.message); process.exitCode = 1; }
}

