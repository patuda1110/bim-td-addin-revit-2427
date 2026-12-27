import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { claudeConfigPath, claudeConfigPaths, configureClaude, configureJson, antigravityConfigPaths } from '../scripts/Configure-Desktop.mjs';

function directory(t) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'bimtd-desktop-'));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  return dir;
}

test('locates Claude Store redirected config and conventional desktop config', t => {
  const dir = directory(t);
  const env = { LOCALAPPDATA: path.join(dir, 'Local'), APPDATA: path.join(dir, 'Roaming') };
  assert.equal(claudeConfigPath(env), path.join(env.APPDATA, 'Claude', 'claude_desktop_config.json'));
  const store = path.join(env.LOCALAPPDATA, 'Packages', 'Claude_pzs8sxrjxfjjc');
  fs.mkdirSync(store, { recursive: true });
  assert.equal(claudeConfigPath(env), path.join(store, 'LocalCache', 'Roaming', 'Claude', 'claude_desktop_config.json'));
  const conventional = path.join(env.APPDATA, 'Claude', 'claude_desktop_config.json');
  fs.mkdirSync(path.dirname(conventional), { recursive: true });
  fs.writeFileSync(conventional, '{}');
  assert.deepEqual(claudeConfigPaths(env), [conventional]);
  const redirected = path.join(store, 'LocalCache', 'Roaming', 'Claude', 'claude_desktop_config.json');
  fs.mkdirSync(path.dirname(redirected), { recursive: true });
  fs.writeFileSync(redirected, '{}');
  assert.deepEqual(claudeConfigPaths(env), [redirected, conventional]);
});

test('registration preserves Claude settings, another server and existing environment, and is idempotent', t => {
  const dir = directory(t);
  const file = path.join(dir, 'claude_desktop_config.json');
  const original = '\uFEFF{"preferences":{"shortcuts":true},"mcpServers":{"other":{"command":"keep"},"bim-td-revit":{"env":{"OTHER":"keep"}}}}';
  fs.writeFileSync(file, original);
  const backup = configureClaude(file, 'node', 'folder with spaces/main.mjs');
  assert.equal(fs.readFileSync(backup, 'utf8'), original);
  const saved = JSON.parse(fs.readFileSync(file, 'utf8'));
  assert.deepEqual(saved.preferences, { shortcuts: true });
  assert.deepEqual(saved.mcpServers.other, { command: 'keep' });
  assert.deepEqual(saved.mcpServers['bim-td-revit'], { command: 'node', args: ['folder with spaces/main.mjs'], env: { OTHER: 'keep', BIMTD_MCP_CLIENT: 'claude-desktop' } });
  assert.equal(configureClaude(file, 'node', 'folder with spaces/main.mjs'), undefined);
  assert.equal(fs.readdirSync(dir).length, 2);
  const runtime = path.join(dir, 'local profile', 'bimTD', 'runtime');
  configureClaude(file, 'node', 'folder with spaces/main.mjs', runtime);
  const updated = JSON.parse(fs.readFileSync(file, 'utf8')).mcpServers;
  assert.deepEqual(updated.other, { command: 'keep' });
  assert.equal(updated['bim-td-revit'].env.OTHER, 'keep');
  assert.equal(updated['bim-td-revit'].env.BIMTD_RUNTIME_DIR, runtime);
  assert.equal(configureClaude(file, 'node', 'folder with spaces/main.mjs', runtime), undefined);
});

test('repairs a raw Windows path without changing valid escaped strings or losing the original', t => {
  const file = path.join(directory(t), 'claude.json');
  const original = '\uFEFF' + String.raw`{"mcpServers":{"bim-td-revit":{"command":"node","args":["main"],"env":{"BIMTD_MCP_CLIENT":"claude-desktop"}},"other":{"command":"D:\Office Tools\node\bin\runner.exe"}},"notes":"quoted \"app\" and \n","path":"C:\\temp\\backup"}`;
  fs.writeFileSync(file, original);
  const backup = configureClaude(file, 'node', 'main');
  assert.equal(fs.readFileSync(backup, 'utf8'), original);
  const doc = JSON.parse(fs.readFileSync(file, 'utf8'));
  assert.equal(doc.mcpServers.other.command, String.raw`D:\Office Tools\node\bin\runner.exe`);
  assert.equal(doc.notes, 'quoted "app" and \n');
  assert.equal(doc.path, String.raw`C:\temp\backup`);
  assert.equal(configureClaude(file, 'node', 'main'), undefined);
});

test('a malformed non-path or ambiguous escape leaves the file byte-for-byte intact', t => {
  const dir = directory(t);
  const file = path.join(dir, 'claude.json');
  for (const original of [String.raw`{"notes":"abc\q"}`,
    String.raw`{"path":"C:\Office\\node"}`,
    String.raw`{"path":"C:\Office\u0061"}`,
    String.raw`{"C:\Office":"value"}`,
    String.raw`{"path":"D:\Office\run",}`]) {
    fs.writeFileSync(file, original);
    assert.throws(() => configureClaude(file, 'node', 'main'));
    assert.equal(fs.readFileSync(file, 'utf8'), original);
    assert.deepEqual(fs.readdirSync(dir), ['claude.json']);
  }
});

test('an invalid existing Claude document remains intact; first use creates the desktop file', t => {
  const dir = directory(t);
  const file = path.join(dir, 'Claude', 'claude_desktop_config.json');
  configureClaude(file, 'node', 'first');
  assert.equal(JSON.parse(fs.readFileSync(file)).mcpServers['bim-td-revit'].args[0], 'first');
  for (const original of ['{broken}', '[]', '{"mcpServers":false}']) {
    fs.writeFileSync(file, original);
    assert.throws(() => configureClaude(file, 'node', 'second'));
    assert.equal(fs.readFileSync(file, 'utf8'), original);
  }
});

test('checking Claude setup distinguishes missing, stale, installed and damaged configurations without writing', t => {
  const dir = directory(t);
  const file = path.join(dir, 'Claude', 'config.json');
  const check = (runtime = 'current') => configureClaude(file, 'node', 'server', runtime, true);
  assert.equal(check(), 'Not set up');
  assert.deepEqual(fs.readdirSync(dir), []);
  configureClaude(file, 'node', 'server', 'current');
  const original = fs.readFileSync(file);
  assert.equal(check(), 'Installed');
  assert.equal(check('moved'), 'Needs update');
  assert.deepEqual(fs.readFileSync(file), original);
  assert.deepEqual(fs.readdirSync(path.dirname(file)), ['config.json']);
  fs.writeFileSync(file, '{broken}');
  assert.throws(check);
  assert.equal(fs.readFileSync(file, 'utf8'), '{broken}');
});

test('single executable migrates both JSON clients and runs without a Node installation', { skip: process.platform !== 'win32' }, t => {
  const root = fileURLToPath(new URL('../', import.meta.url));
  const destination = path.join(directory(t), 'export with spaces');
  const exported = spawnSync('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
    path.join(root, 'scripts/Export-Package.ps1'), '-Year', '2023', '-Runtime', 'net48', '-IncludeMcp', '-Destination', destination],
    { encoding: 'utf8', windowsHide: true });
  assert.equal(exported.status, 0, exported.stderr);
  const exe=path.join(destination,'bimTD-MCP.exe');
  const env={ ...process.env, PATH:'', USERPROFILE:destination, LOCALAPPDATA:path.join(destination,'local'),
    APPDATA:path.join(destination,'roaming'), CODEX_HOME:path.join(destination,'codex') };
  const files=[claudeConfigPath(env), ...antigravityConfigPaths(env)];
  for (const file of files) {
    fs.mkdirSync(path.dirname(file),{recursive:true});
    fs.writeFileSync(file,JSON.stringify({mcpServers:{'bim-td-revit':{command:'node',args:['old/server/main.mjs'],env:{KEEP:'yes'}},other:{command:'keep'}}}));
  }
  for (let i=0;i<2;i++) {
    const migrated=spawnSync(exe,['--configure','migrate'],{cwd:path.dirname(destination),env,encoding:'utf8',windowsHide:true});
    assert.equal(migrated.status,0,migrated.stderr);
  }
  for (const file of files) {
    const config=JSON.parse(fs.readFileSync(file,'utf8')).mcpServers;
    assert.equal(config['bim-td-revit'].command,exe);
    assert.deepEqual(config['bim-td-revit'].args,[]);
    assert.equal(config['bim-td-revit'].env.KEEP,'yes');
    assert.equal(config.other.command,'keep');
    assert.equal(fs.readdirSync(path.dirname(file)).filter(f=>f.endsWith('.bak')).length,1);
  }
  assert.ok(!fs.existsSync(path.join(destination,'server')));
  const response=spawnSync(exe,[],{cwd:path.dirname(destination),env,encoding:'utf8',windowsHide:true,
    input:JSON.stringify({jsonrpc:'2.0',id:1,method:'initialize',params:{clientInfo:{name:'qa'}}})+'\n'});
  assert.equal(response.status,0,response.stderr);
  assert.equal(JSON.parse(response.stdout).result.serverInfo.name,'bim-td-revit');
});

test('Antigravity configuration follows the user profile, keeps other MCPs and detects legacy settings',t=>{
  const root=directory(t);
  const env={USERPROFILE:path.join(root,'Agent user')};
  const current=path.join(env.USERPROFILE,'.gemini','config','mcp_config.json');
  const legacy=path.join(env.USERPROFILE,'.gemini','antigravity','mcp_config.json');
  assert.deepEqual(antigravityConfigPaths(env),[current]);
  fs.mkdirSync(path.dirname(legacy),{recursive:true});
  fs.writeFileSync(legacy,JSON.stringify({mcpServers:{other:{command:'keep'}}}));
  assert.deepEqual(antigravityConfigPaths(env),[current,legacy]);
  const config=(file,read)=>configureJson(file,'node','xyz.mjs','runtime',read,'antigravity-desktop');
  for(const file of [current,legacy]){
    assert.equal(config(file,true),'Not set up');
    config(file,false);
    assert.equal(config(file,true),'Installed');
    const {mcpServers}=JSON.parse(fs.readFileSync(file));
    assert.equal(mcpServers['bim-td-revit'].env.BIMTD_MCP_CLIENT,'antigravity-desktop');
    if(file===legacy)assert.equal(mcpServers.other.command,'keep');
  }
});

test('Codex setup can still verify the registered server when the Store CLI denies launch', t => {
  const dir = directory(t);
  const folder = path.join(dir, 'scripts');
  const home = path.join(dir, 'codex');
  const npm = path.join(dir, 'npm', 'node_modules', '@openai', 'codex', 'bin');
  for (const d of [folder,home,npm]) fs.mkdirSync(d,{recursive:true});
  const file=path.join(home,'config.toml');
  const config='[tui]\nanimations = true\n';
  fs.writeFileSync(file,config);
  const script=path.join(folder,'Configure-Desktop.mjs');
  fs.copyFileSync(new URL('../scripts/Configure-Desktop.mjs',import.meta.url),script);
  const server=path.join(dir,'bimTD-MCP.exe');
  fs.writeFileSync(server,'');
  const store=path.join(dir,'inaccessible-codex.exe');
  fs.writeFileSync(store,'');
  const shim=path.join(dir,'store.cjs');
  // Simulate the Windows package lookup and OS error on any CI platform.
  fs.writeFileSync(shim,[
    "const cp=require('node:child_process'), spawn=cp.spawnSync;",
    "cp.spawnSync=(exe,args,opts)=>{",
    " if(exe.endsWith('powershell.exe'))return {status:0,stdout:process.env.STORE_CLI};",
    " if(exe===process.env.STORE_CLI)return {status:null,error:{code:'EPERM'}};",
    " return spawn(exe,args,opts);};",
    "require('node:module').syncBuiltinESMExports();"
  ].join('\n'));
  const cli=path.join(npm,'codex.js');
  fs.writeFileSync(cli,[
    "if(process.argv.slice(2).join(' ')!=='mcp list --json')process.exit(3);",
    "console.log(JSON.stringify([{name:'bim-td-revit',enabled:true,transport:{type:'stdio',",
    "command:process.env.REGISTERED,env:{BIMTD_MCP_CLIENT:'codex-desktop'}}}]));"
  ].join('\n'));
  const env={...process.env,USERPROFILE:dir,CODEX_HOME:home,LOCALAPPDATA:dir,APPDATA:dir,STORE_CLI:store};
  for(const [registered,status] of [[server,'Installed'],[store,'Needs update']]){
    const run=spawnSync(process.execPath,['--require',shim,script,'status','codex','--locations'],
      {env:{...env,REGISTERED:registered},encoding:'utf8',windowsHide:true});
    assert.equal(run.status,0,run.stderr);
    assert.deepEqual(run.stdout.trim().split(/\r?\n/),[status,server,file]);
    assert.equal(fs.readFileSync(file,'utf8'),config);
  }
  fs.writeFileSync(cli,"console.error('private-config-marker');process.exit(2);");
  const failed=spawnSync(process.execPath,['--require',shim,script,'codex'],{env,encoding:'utf8',windowsHide:true});
  assert.notEqual(failed.status,0);
  assert.doesNotMatch(failed.stderr,/private-config-marker/);
  assert.deepEqual(fs.readdirSync(home),['config.toml']);
  assert.equal(fs.readFileSync(file,'utf8'),config);
});
