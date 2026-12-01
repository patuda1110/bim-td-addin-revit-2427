import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { claudeConfigPath, configureClaude } from '../scripts/Configure-Desktop.mjs';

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
