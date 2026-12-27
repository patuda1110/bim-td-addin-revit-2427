import test from 'node:test';
import assert from 'node:assert/strict';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {mkdtemp, mkdir, readdir, readFile, copyFile, writeFile, access, rm} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {fileURLToPath} from 'node:url';

const root = fileURLToPath(new URL('../', import.meta.url));
const ps = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32/WindowsPowerShell/v1.0/powershell.exe');
const run = (script, args = [], env = process.env) => promisify(execFile)(ps,
  ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script, ...args], {env, windowsHide: true});
async function sandbox(t) {
  const dir = await mkdtemp(path.join(tmpdir(), 'bimtd-standalone-'));
  t.after(() => rm(dir, {recursive: true, force: true}));
  for (const part of ['appdata', 'profile', 'empty-path']) await mkdir(path.join(dir, part));
  return {dir, env: {...process.env, APPDATA: path.join(dir, 'appdata'),
    USERPROFILE: path.join(dir, 'profile'), CODEX_HOME: path.join(dir, 'profile/.codex'),
    PATH: path.join(dir, 'empty-path')}};
}

test('install and uninstall work without Node or Codex on PATH', async t => {
  const {dir, env} = await sandbox(t);
  const output = await run(path.join(root, 'scripts/Install.ps1'), ['-Year', '2023'], env);
  assert.match(output.stdout, /Installed bimTD/);
  assert.match(output.stdout, /No MCP connection or Codex setup is required/);
  const manifest = path.join(env.APPDATA, 'Autodesk/Revit/Addins/2023/BIMTD.Revit.addin');
  assert.match(await readFile(manifest, 'utf8'), /BimTd.Loader.dll/);
  await assert.rejects(access(path.join(dir, 'profile/.codex/config.toml')));
  await run(path.join(root, 'scripts/Uninstall.ps1'), ['-Year', '2023'], env);
  await assert.rejects(access(manifest));
});

test('standalone export is clean, installable without Node, and refuses overwrite', async t => {
  const {dir, env} = await sandbox(t);
  const destination = path.join(dir, 'bimTD');
  const exporter = path.join(root, 'scripts/Export-Package.ps1');
  await run(exporter, ['-Year', '2023', '-Destination', destination]);
  assert.deepEqual((await readdir(destination)).sort(), ['BIMTD.package.json', 'INSTALL.txt', 'bin', 'scripts']);
  const marker = JSON.parse(await readFile(path.join(destination, 'BIMTD.package.json'), 'utf8'));
  assert.equal(marker.product, 'BIM TD'); assert.equal(marker.mcpIncluded, false);
  const buildDir = path.join(destination, 'bin/2023/net48');
  const info = JSON.parse((await readFile(path.join(buildDir, 'build-info.json'), 'utf8')).replace(/^\uFEFF/, ''));
  for (const file of [info.assemblyFile, info.loaderFile]) await access(path.join(buildDir, file));
  assert.deepEqual(await readdir(path.join(buildDir, 'revisions')), [info.sha256]);
  assert.deepEqual(await readdir(path.join(buildDir, 'loader')), [info.loaderSha256]);
  await run(path.join(destination, 'scripts/Install.ps1'), ['-Year', '2023'], env);
  await assert.rejects(run(path.join(destination, 'scripts/Install.ps1'), ['-Year', '2023', '-ConfigureCodex'], env), /MCP server/);
  await assert.rejects(run(exporter, ['-Year', '2023', '-Destination', destination]), /already exists/);
});

test('export rejects tampered binaries before creating output', async t => {
  const {dir} = await sandbox(t);
  const fixture = path.join(dir, 'source');
  await mkdir(path.join(fixture, 'scripts'), {recursive: true});
  await copyFile(path.join(root, 'scripts/Export-Package.ps1'), path.join(fixture, 'scripts/Export-Package.ps1'));
  const buildDir = path.join(fixture, 'bin/2023/net48');
  await mkdir(buildDir, {recursive: true});
  const info = JSON.parse((await readFile(path.join(root, 'bin/2023/net48/build-info.json'), 'utf8')).replace(/^\uFEFF/, ''));
  await writeFile(path.join(buildDir, 'build-info.json'), JSON.stringify(info));
  const engine = path.join(buildDir, info.assemblyFile);
  await mkdir(path.dirname(engine), {recursive: true});
  await writeFile(engine, 'tampered');
  const destination = path.join(dir, 'rejected');
  await assert.rejects(run(path.join(fixture, 'scripts/Export-Package.ps1'), ['-Destination', destination]), /checksum/);
  await assert.rejects(access(destination));
});

test('MCP-enabled export contains server assets but excludes local session state', async t => {
  const {dir} = await sandbox(t);
  const destination = path.join(dir, 'with-mcp');
  await run(path.join(root, 'scripts/Export-Package.ps1'), ['-Destination', destination, '-IncludeMcp']);
  const marker = JSON.parse(await readFile(path.join(destination, 'BIMTD.package.json'), 'utf8'));
  assert.equal(marker.mcpIncluded, true);
  await access(path.join(destination, 'bimTD-MCP.exe'));
  for (const excluded of ['runtime', 'backups', 'src', 'debug.log', 'node', 'server', 'package.json', 'scripts/Configure-Desktop.mjs']) await assert.rejects(access(path.join(destination, excluded)));
});

test('export rejects old loaders and metadata paths outside the build', async t => {
  const {dir} = await sandbox(t);
  const fixture = path.join(dir, 'source');
  const buildDir = path.join(fixture, 'bin/2023/net48');
  await mkdir(path.join(fixture, 'scripts'), {recursive: true});
  await mkdir(buildDir, {recursive: true});
  await copyFile(path.join(root, 'scripts/Export-Package.ps1'), path.join(fixture, 'scripts/Export-Package.ps1'));
  const info = JSON.parse((await readFile(path.join(root, 'bin/2023/net48/build-info.json'), 'utf8')).replace(/^\uFEFF/, ''));
  const metadata = path.join(buildDir, 'build-info.json');
  const exporter = path.join(fixture, 'scripts/Export-Package.ps1');
  const destination = path.join(dir, 'rejected');
  await writeFile(metadata, JSON.stringify({...info, packageFormatVersion: 0}));
  await assert.rejects(run(exporter, ['-Destination', destination]), /Rebuild both engine and loader/);
  await writeFile(metadata, JSON.stringify({...info, assemblyFile: '..\\..\\outside.dll'}));
  await assert.rejects(run(exporter, ['-Destination', destination]), /Binary path is invalid/);
  await assert.rejects(access(destination));
});

test('loader finds standalone and legacy package roots using compiled helper', async t => {
  const {dir} = await sandbox(t);
  const compiler = path.join(process.env.SystemRoot, 'Microsoft.NET/Framework64/v4.0.30319/csc.exe');
  const exe = path.join(dir, 'PackageLocationTests.exe');
  await promisify(execFile)(compiler, ['/nologo', '/target:exe', '/out:' + exe,
    path.join(root, 'src/Loader/PackageLocation.cs'), path.join(root, 'tests/PackageLocationTests.cs')], {windowsHide: true});
  const result = await promisify(execFile)(exe, [], {windowsHide: true});
  assert.match(result.stdout, /PASS standalone root/);
});
