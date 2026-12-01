// @vitest-environment node
import { describe, expect, it } from 'vitest';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';
import { build } from 'vite';
import { maximumUiGzipBytes, requireUiGzipBudget } from '../build/bundleBudget';

describe('single-file embedded UI budget', () => {
  it('rejects equality at the strict decimal 70 KB boundary', () => {
    expect(maximumUiGzipBytes).toBe(70_000);
    expect(() => requireUiGzipBudget(69_999)).not.toThrow();
    expect(() => requireUiGzipBudget(70_000)).toThrow('must be < 70000');
    expect(() => requireUiGzipBudget(70_001)).toThrow();
  });

  it('builds the real UI as one inlined HTML asset within budget', async () => {
    const result = await build({ configFile: fileURLToPath(new URL('../vite.config.ts', import.meta.url)), logLevel: 'silent', build: { write: false } });
    if (!('output' in result)) throw new Error('Expected one Rollup build.');
    expect(result.output).toHaveLength(1);
    const html = result.output.find(item => item.type === 'asset' && item.fileName === 'index.html');
    if (!html || html.type !== 'asset') throw new Error('Expected an HTML asset.');
    expect(gzipSync(html.source).length).toBeLessThan(maximumUiGzipBytes);
    expect(String(html.source)).not.toMatch(/<script[^>]+src=|<link[^>]+rel="stylesheet"/);
  }, 30_000);
});
