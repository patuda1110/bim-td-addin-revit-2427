import test from 'node:test';
import assert from 'node:assert/strict';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {mkdtemp,readdir,rm,mkdir,copyFile,writeFile,access,readFile} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
test('Install WhatIf validates real build hash without creating registration or backup',async t=>{
  if(process.platform!=='win32'){t.skip('Windows registration');return;}
  const appdata=await mkdtemp(path.join(tmpdir(),'bimtd-install-'));
  t.after(()=>rm(appdata,{recursive:true,force:true}));
  const script=fileURLToPath(new URL('../scripts/Install.ps1',import.meta.url));
  const run=await promisify(execFile)('powershell.exe',['-NoProfile','-ExecutionPolicy','Bypass','-File',script,'-Year','2023','-WhatIf'],{env:{...process.env,APPDATA:appdata},windowsHide:true});
  assert.match(run.stdout,/BIM TD/);assert.deepEqual(await readdir(appdata),[]);
});
test('failed fresh Codex registration restores absence and protects backup ACL',async t=>{
  if(process.platform!=='win32'){t.skip('Windows registration');return;}
  const dir=await mkdtemp(path.join(tmpdir(),'bimtd-rollback-'));t.after(()=>rm(dir,{recursive:true,force:true}));
  for(const part of ['scripts','bin/2023/net48','server','tools','profile','appdata'])await mkdir(path.join(dir,part),{recursive:true});
  await writeFile(path.join(dir,'server/main.mjs'),'// MCP server presence fixture\n');
  const info=JSON.parse((await readFile(new URL('../bin/2023/net48/build-info.json',import.meta.url),'utf8')).replace(/^\uFEFF/,''));
  const rel=info.assemblyFile||'BimTd.Revit.dll';
  const sourceDll=path.join(fileURLToPath(new URL('../bin/2023/net48/',import.meta.url)),rel);
  await mkdir(path.dirname(path.join(dir,'bin/2023/net48',rel)),{recursive:true});
  await copyFile(sourceDll,path.join(dir,'bin/2023/net48',rel));
  if(info.loaderFile){
    const loaderSource=path.join(fileURLToPath(new URL('../bin/2023/net48/',import.meta.url)),info.loaderFile);
    const loaderTarget=path.join(dir,'bin/2023/net48',info.loaderFile);
    await mkdir(path.dirname(loaderTarget),{recursive:true});await copyFile(loaderSource,loaderTarget);
  }
  for(const [source,target] of [['../scripts/Install.ps1','scripts/Install.ps1'],['../bin/2023/net48/build-info.json','bin/2023/net48/build-info.json']])await copyFile(fileURLToPath(new URL(source,import.meta.url)),path.join(dir,target));
  await writeFile(path.join(dir,'tools/codex.cmd'),'@echo off\r\nif "%2"=="add" (\r\nmkdir "%USERPROFILE%\\.codex" 2>nul\r\necho [mcp_servers.bim-td-revit] > "%USERPROFILE%\\.codex\\config.toml"\r\nexit /b 0\r\n)\r\nexit /b 1\r\n');
  const env={...process.env,APPDATA:path.join(dir,'appdata'),USERPROFILE:path.join(dir,'profile'),CODEX_HOME:path.join(dir,'profile/.codex'),PATH:path.join(dir,'tools')+';'+process.env.PATH};
  await assert.rejects(promisify(execFile)('powershell.exe',['-NoProfile','-ExecutionPolicy','Bypass','-File',path.join(dir,'scripts/Install.ps1'),'-Year','2023','-ConfigureCodex'],{env,windowsHide:true}));
  await assert.rejects(access(path.join(dir,'profile/.codex/config.toml')));
  const backups=await readdir(path.join(dir,'backups'));assert.equal(backups.length,1);
  const acl=await promisify(execFile)('powershell.exe',['-NoProfile','-Command',`(Get-Acl -LiteralPath '${path.join(dir,'backups',backups[0]).replaceAll("'","''")}').AreAccessRulesProtected`],{windowsHide:true});
  assert.equal(acl.stdout.trim(),'True');
});
