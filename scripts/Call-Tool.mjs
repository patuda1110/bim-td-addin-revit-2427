import {spawn} from 'node:child_process';
import {readFile} from 'node:fs/promises';
import {fileURLToPath} from 'node:url';
const [name,argsFile]=process.argv.slice(2);
if(!name){console.error('Cần tên công cụ và đường dẫn JSON tham số (nếu có).');process.exit(2);}
const args=argsFile?JSON.parse((await readFile(argsFile,'utf8')).replace(/^\uFEFF/,'')):{};
const child=spawn(process.execPath,[fileURLToPath(new URL('../server/main.mjs',import.meta.url))],{windowsHide:true,stdio:['pipe','pipe','inherit']});
let id=0,buffer='';const pending=new Map();
child.stdout.on('data',b=>{buffer+=b;let n;while((n=buffer.indexOf('\n'))>=0){const r=JSON.parse(buffer.slice(0,n));buffer=buffer.slice(n+1);pending.get(r.id)?.(r);pending.delete(r.id);}});
function request(method,params){return new Promise((resolve,reject)=>{const current=++id;const timer=setTimeout(()=>reject(Error('Hết hạn chờ MCP; với thao tác ghi cần đọc lại trạng thái trước khi gửi lại.')),35000);pending.set(current,r=>{clearTimeout(timer);r.error?reject(Error(r.error.message)):resolve(r.result);});child.stdin.write(JSON.stringify({jsonrpc:'2.0',id:current,method,params})+'\n');});}
try {
  await request('initialize',{protocolVersion:'2025-06-18',capabilities:{},clientInfo:{name:'BIM TD Task',version:'0.2.0'}});
  child.stdin.write(JSON.stringify({jsonrpc:'2.0',method:'notifications/initialized'})+'\n');
  const result=await request('tools/call',{name,arguments:args});
  if(result.isError){console.error(result.content.map(x=>x.text??'').join('\n'));process.exitCode=1;}
  else for(const item of result.content)if(item.type==='text'){try{console.log(JSON.stringify(JSON.parse(item.text),null,2));}catch{console.log(item.text);}}
} catch(e){console.error(e.message);process.exitCode=1;}
finally{child.stdin.end();child.kill();}
