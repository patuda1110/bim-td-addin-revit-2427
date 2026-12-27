import { registerHooks, createRequire } from 'node:module';
import { getAsset, getAssetKeys } from 'node:sea';
import { pathToFileURL } from 'node:url';

// All modules are embedded. Resolve only this build's resources, never loose scripts
// from the working directory or an agent's installation.
const base = pathToFileURL(process.execPath);
const modules = new Map(getAssetKeys().filter(key=>key.endsWith('.mjs')).map(key=>[new URL(key,base).href,key]));
registerHooks({
  resolve(specifier, context, next) {
    if (specifier.startsWith('node:')) return next(specifier,context);
    const url = new URL(specifier,context.parentURL || base).href;
    if (!modules.has(url)) throw new Error('Unknown MCP module.');
    return {url, shortCircuit:true};
  },
  load(url,context,next) {
    const key=modules.get(url);
    if (!key) return next(url,context);
    return {format:'module', source:getAsset(key,'utf8'), shortCircuit:true};
  }
});
const require=createRequire(base);
const mode=process.argv[2];
if (mode==='--license') process.stdout.write(getAsset('LICENSE','utf8'));
else if (mode==='--configure') {
  process.argv.splice(2,1);
  const { main }=require('./scripts/Configure-Desktop.mjs');
  try { main(); } catch (e) { console.error(e.message); process.exitCode=1; }
} else require('./server/main.mjs');
