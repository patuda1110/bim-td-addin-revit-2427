import { execFile } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import net from 'node:net';
import { promisify } from 'node:util';
import { discoverEndpoint, windowsPowerShell } from './bridge.mjs';

const exec = promisify(execFile);

// The desktop apps can share settings and handshake names with their CLI clients.
export async function desktopParent() {
  if (process.platform !== 'win32') return '';
  const script = [
    '$ErrorActionPreference="Stop"',
    '$ancestor=' + process.ppid,
    'for($i=0;$i -lt 16 -and $ancestor -gt 0;$i++){',
    '$p=Get-CimInstance Win32_Process -Filter ("ProcessId="+$ancestor)',
    'if(!$p){break}',
    '$path=$p.ExecutablePath',
    'if($p.Name -ieq "Claude.exe" -and $path -match "[\\\\/](WindowsApps[\\\\/]Claude_[^\\\\/]+|AnthropicClaude|Programs[\\\\/]Claude|Claude[\\\\/]app-[^\\\\/]+)[\\\\/]" -and $path -notmatch "[\\\\/](cli|resources)[\\\\/]"){ "claude-desktop";break }',
    'if($p.Name -in @("Codex.exe","ChatGPT.exe") -and $path -match "[\\\\/](WindowsApps[\\\\/]OpenAI\\.(Codex|ChatGPT)[^\\\\/]*|Programs[\\\\/](Codex|ChatGPT)|Codex[\\\\/]app-[^\\\\/]+)[\\\\/]" -and $path -notmatch "[\\\\/](resources|vendor)[\\\\/]"){ "codex-desktop";break }',
    'if($p.Name -match "^(Google )?Antigravity( IDE| 2)?\\.exe$" -and $path -notmatch "[\\\\/](cli|resources)[\\\\/]"){ "antigravity-desktop";break }',
    'if($p.ParentProcessId -eq $ancestor){break}',
    '$ancestor=$p.ParentProcessId}'].join('\n');
  try {
    const { stdout } = await exec(windowsPowerShell, ['-NoProfile', '-NonInteractive', '-Command', script],
      { windowsHide: true, timeout: 8000, maxBuffer: 1024 });
    return stdout.trim();
  } catch { return ''; }
}

export function createDesktopPresence(options, { parent = desktopParent, discover = discoverEndpoint,
  retryMs = 4500, hint = process.env.BIMTD_MCP_CLIENT } = {}) {
  let identity, initialized = false, ended = false, socket, timer;
  async function connect() {
    let candidate;
    try {
      const ep = await discover(options);
      if (ended) return;
      if (!ep.desktopPresence) throw Error('Legacy listener');
      const id = randomUUID();
      candidate = net.createConnection({ host: '127.0.0.1', port: ep.port });
      socket = candidate;
      candidate.setTimeout(5000, () => candidate.destroy());
      candidate.once('connect', () => candidate.write(JSON.stringify({ id, token: ep.token, session: ep.session,
        operation: 'desktop_session', desktopClient: identity, deadlineUnixMs: Date.now() + 5000 }) + '\n'));
      let buffer = '';
      const read = chunk => {
        buffer += chunk.toString('utf8');
        if (buffer.length > 8192) return candidate.destroy();
        if (!buffer.includes('\n')) return;
        try {
          const reply = JSON.parse(buffer.split('\n')[0]);
          if (!reply.ok || reply.id !== id || reply.result?.connection?.session !== ep.session) return candidate.destroy();
          candidate.setTimeout(0);
          candidate.off('data', read);
        } catch { candidate.destroy(); }
      };
      candidate.on('data', read);
      candidate.on('error', () => candidate.destroy());
      candidate.once('close', retry);
    } catch { retry(); }
  }
  function retry() {
    if (!ended) { timer = setTimeout(connect, retryMs); timer.unref(); }
  }
  return {
    initialize(info) {
      if (initialized || !info || typeof info.name !== 'string') return;
      const name = info.name.toLowerCase();
      identity = parent().then(app => {
        if (app !== 'claude-desktop' && app !== 'codex-desktop' && app !== 'antigravity-desktop') return '';
        return (hint === app || name.includes(app.split('-')[0]) || (app === 'codex-desktop' && name.includes('chatgpt'))) ? app : '';
      });
    },
    async initialized() {
      if (!identity || initialized || ended) return;
      initialized = true;
      identity = await identity;
      if (identity && !ended) await connect();
    },
    close() { ended = true; clearTimeout(timer); socket?.destroy(); }
  };
}
