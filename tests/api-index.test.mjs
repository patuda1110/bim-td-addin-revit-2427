import test from 'node:test';
import assert from 'node:assert/strict';
import {mkdtemp,writeFile,readFile,rm,mkdir} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {fileURLToPath} from 'node:url';
test('local XML index preserves API identity, cref, parameters and escaped text',async t=>{
  const dir=await mkdtemp(path.join(tmpdir(),'bimtd-api-'));t.after(()=>rm(dir,{recursive:true,force:true}));
  await writeFile(path.join(dir,'RevitAPI.xml'),'<doc><assembly><name>RevitAPI</name></assembly><members><member name="M:Autodesk.Revit.DB.Wall.Create(System.String)"><summary>Create &amp; return <see cref="T:Autodesk.Revit.DB.Wall"/>.</summary><param name="name">Wall name</param><remarks>Use transaction.</remarks></member><member name="P:Autodesk.Revit.DB.Wall.Name"><summary>The name.</summary></member></members></doc>');
  const script=fileURLToPath(new URL('../scripts/build_api_index.py',import.meta.url));
  await promisify(execFile)((process.env.PYTHON || 'python'),[script,'--source',dir,'--output',path.join(dir,'index.json'),'--year','2023']);
  const index=JSON.parse(await readFile(path.join(dir,'index.json'),'utf8'));
  assert.equal(index.year,2023);assert.equal(index.members.length,2);assert.equal(index.sources[0].assembly,'RevitAPI');
  assert.match(index.members[0].summary,/Create & return.*Autodesk.Revit.DB.Wall/);
  assert.equal(index.members[0].parameters[0].name,'name');
  const {ApiIndex}=await import('../server/api-index.mjs');const api=new ApiIndex({indexFile:path.join(dir,'index.json')});
  const result=await api.search({query:'Wall Create',limit:5});assert.equal(result.total,1);assert.equal(result.items[0].id,'M:Autodesk.Revit.DB.Wall.Create(System.String)');
  const member=await api.member({id:result.items[0].id});assert.equal(member.items[0].remarks,'Use transaction.');
  await assert.rejects(api.search({query:'Wall',year:2027}),/2027/);
});
test('API indexes for different Revit years stay separate',async t=>{
  const root=await mkdtemp(path.join(tmpdir(),'bimtd-api-years-'));t.after(()=>rm(root,{recursive:true,force:true}));
  for(const year of [2023,2027]){await mkdir(path.join(root,String(year)));await writeFile(path.join(root,String(year),'index.json'),JSON.stringify({schemaVersion:1,year,sources:[],members:[{id:'T:Autodesk.Revit.DB.Wall',kind:'type',assembly:'RevitAPI',summary:'Wall '+year}]}));}
  const {ApiIndex}=await import('../server/api-index.mjs');const api=new ApiIndex({indexRoot:root});
  assert.equal((await api.search({query:'Wall',year:2027})).year,2027);
  assert.equal((await api.search({query:'Wall'})).year,2023);
  await assert.rejects(api.search({query:'Wall',year:2026}),/2026/);
});
