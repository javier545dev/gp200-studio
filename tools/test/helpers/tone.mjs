// Test signals written with ffmpeg's lavfi sources (sine, silence).
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { join } from 'node:path';

export function tone(dir, name, source, seconds) {
  const file = join(dir, name);
  const r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-f', 'lavfi', '-i', `${source}:d=${seconds}`, '-ac', '1', file]);
  assert.equal(r.status, 0, String(r.stderr));
  return file;
}
