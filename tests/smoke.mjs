import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
const server=fileURLToPath(new URL('../server/main.mjs',import.meta.url));
const child=spawn(process.execPath,[server,...process.argv.slice(2)],{windowsHide:true,stdio:['pipe','pipe','inherit']});
let counter=0,buffer='';const pending=new Map();
child.stdout.on('data',b=>{buffer+=b.toString();let n;while((n=buffer.indexOf('\n'))>=0){const r=JSON.parse(buffer.slice(0,n));buffer=buffer.slice(n+1);pending.get(r.id)?.(r);pending.delete(r.id);}});
function request(method,params={}) {return new Promise((resolve,reject)=>{
  const id=++counter;const timer=setTimeout(()=>{pending.delete(id);reject(Error('MCP timeout'));},35000);
  pending.set(id,r=>{clearTimeout(timer);r.error?reject(Error(r.error.message)):resolve(r.result);});
  child.stdin.write(JSON.stringify({jsonrpc:'2.0',id,method,params})+'\n');
});}
try {
  const init=await request('initialize',{protocolVersion:'2025-06-18',capabilities:{},clientInfo:{name:'BIM TD Check',version:'0.1.0'}});
  console.log(JSON.stringify({stage:'mcp-handshake',server:init.serverInfo}));
  child.stdin.write(JSON.stringify({jsonrpc:'2.0',method:'notifications/initialized'})+'\n');
  const list=await request('tools/list');console.log(JSON.stringify({stage:'tools',names:list.tools.map(t=>t.name)}));
  let failed=false;
  for(const name of ['bimtd_status','bimtd_document','bimtd_levels','bimtd_selection']) {
    const r=await request('tools/call',{name,arguments:{}});
    console.log(JSON.stringify({stage:name,...r}));if(r.isError)failed=true;
  }
  if(failed)process.exitCode=1;
} catch(e) {console.error(e.message);process.exitCode=1;}
finally {child.stdin.end();child.kill();}
