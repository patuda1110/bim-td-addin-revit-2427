import {readFile} from 'node:fs/promises';
import {fileURLToPath} from 'node:url';
import path from 'node:path';

export class ApiIndex {
  constructor({indexFile,indexRoot=fileURLToPath(new URL('../data/api/',import.meta.url)),defaultYear=2023}={}) {this.indexFile=indexFile;this.indexRoot=indexRoot;this.defaultYear=defaultYear;this.loading=new Map();}
  async load(year) {
    const wanted=year??this.defaultYear;
    const file=this.indexFile??path.join(this.indexRoot,String(wanted),'index.json');
    if(!this.loading.has(file))this.loading.set(file,readFile(file,'utf8').then(s=>{
      const data=JSON.parse(s.replace(/^\uFEFF/,''));
      if(data.schemaVersion!==1||!Array.isArray(data.members))throw Error('Chỉ mục API không hợp lệ.');
      return {...data,members:data.members.map(m=>({...m,searchText:(m.id+' '+m.summary).toLowerCase()}))};
    }).catch(()=>{this.loading.delete(file);throw Error(`Chưa có chỉ mục tài liệu API Revit ${wanted}. Chạy build_api_index.py với thư mục Revit đúng phiên bản.`);}));
    const data=await this.loading.get(file);
    if(year!==undefined&&year!==data.year)throw Error(`Chưa có chỉ mục API Revit ${year}; hiện có ${data.year}. Không thay tài liệu năm khác.`);
    return data;
  }
  async search({query,assembly,kind,offset=0,limit=10,year}={}) {
    if(typeof query!=='string'||!query.trim()||query.length>200||!Number.isInteger(offset)||offset<0||!Number.isInteger(limit)||limit<1||limit>50)throw Error('Tham số tìm API không hợp lệ.');
    const data=await this.load(year);const q=query.toLowerCase().trim();const terms=q==='*'?[]:q.split(/\s+/).filter(Boolean);
    const ranked=[];
    for(const m of data.members){
      if(assembly&&m.assembly!==assembly||kind&&m.kind!==kind||!terms.every(t=>m.searchText.includes(t)))continue;
      const id=m.id.toLowerCase();const score=(id.includes(q)?100:0)+terms.reduce((n,t)=>n+(id.includes(t)?10:1),0);
      ranked.push({m,score});
    }
    ranked.sort((a,b)=>b.score-a.score||a.m.id.localeCompare(b.m.id));
    const items=ranked.slice(offset,offset+limit).map(({m})=>({id:m.id,assembly:m.assembly,kind:m.kind,summary:m.summary.slice(0,800)}));
    return {year:data.year,total:ranked.length,offset,items,nextOffset:offset+items.length<ranked.length?offset+items.length:null,sources:data.sources.map(s=>({assembly:s.assembly,members:s.members}))};
  }
  async member({id,assembly,year}={}) {
    if(typeof id!=='string'||!id||id.length>2000)throw Error('Cần ID thành viên API chính xác từ kết quả tìm kiếm.');
    const data=await this.load(year);const found=data.members.filter(m=>m.id===id&&(!assembly||m.assembly===assembly));
    return {year:data.year,items:found.map(({searchText,...m})=>m),found:found.length>0};
  }
}
export const apiIndex=new ApiIndex();
