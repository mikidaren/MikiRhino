// @vitest-environment node
import { describe, expect, it } from 'vitest';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';
import { createRequire } from 'node:module';
import { build } from 'vite';
import { maximumUiGzipBytes, requireUiGzipBudget } from '../build/bundleBudget';
const { JSDOM } = createRequire(import.meta.url)('jsdom');

describe('single-file embedded UI budget', () => {
  it('rejects equality at the strict decimal 70 KB boundary', () => {
    expect(maximumUiGzipBytes).toBe(70_000);
    expect(() => requireUiGzipBudget(69_999)).not.toThrow();
    expect(() => requireUiGzipBudget(70_000)).toThrow('must be < 70000');
    expect(() => requireUiGzipBudget(70_001)).toThrow();
  });

  it('builds the real UI as one inlined HTML asset within budget', async () => {
    const result = await build({ configFile: fileURLToPath(new URL('../vite.config.ts', import.meta.url)), logLevel: 'silent',
      define: { 'import.meta.env.DEV': 'false', 'import.meta.env.PROD': 'true' }, build: { write: false } });
    if (!('output' in result)) throw new Error('Expected one Rollup build.');
    expect(result.output).toHaveLength(1);
    const html = result.output.find(item => item.type === 'asset' && item.fileName === 'index.html');
    if (!html || html.type !== 'asset') throw new Error('Expected an HTML asset.');
    expect(gzipSync(html.source).length).toBeLessThan(maximumUiGzipBytes);
    expect(String(html.source)).not.toMatch(/<script[^>]+src=|<link[^>]+rel="stylesheet"/);
    expect(String(html.source)).not.toMatch(/<script\b[^>]*(?:crossorigin|type=["']module["'])/i);
    const script = String(html.source).match(/<script\b[^>]*>[\s\S]*?<\/script>/gi) ?? [];
    expect(script.length).toBeGreaterThan(0);
    expect(String(html.source).lastIndexOf('<script')).toBeGreaterThan(String(html.source).indexOf('id="app"'));
    for (const url of ['about:blank', 'data:text/html;charset=utf-8,host-document']) {
      const requests: unknown[] = [];
      const dom = new JSDOM(String(html.source), { url, runScripts: 'dangerously', beforeParse(browser: Window & typeof globalThis) {
        browser.HTMLCanvasElement.prototype.getContext = () => null;
        Object.defineProperty(browser, 'chrome', { value: { webview: {
          postMessage: (request: unknown) => requests.push(request), addEventListener() {}, removeEventListener() {},
        } } });
      } });
      try {
        expect(dom.window.document.querySelector('#app .app-shell')).not.toBeNull();
        expect(dom.window.document.querySelector('[data-panel-error]')).toBeNull();
        expect(requests).toContainEqual(expect.objectContaining({ type: 'ready' }));
        dom.window.onerror('secret-key must never appear', 'https://private.example', 1, 1, new Error('secret-key'));
        expect(dom.window.document.querySelector('[data-panel-error]')!.textContent).toContain('面板加载失败');
        expect(dom.window.document.body.textContent).not.toContain('secret-key');
        const rejection = new dom.window.Event('unhandledrejection', { cancelable: true });
        Object.defineProperty(rejection, 'reason', { value: 'secret-key' }); dom.window.dispatchEvent(rejection);
        expect(rejection.defaultPrevented).toBe(true); expect(dom.window.document.querySelectorAll('[data-panel-error]')).toHaveLength(1);
      } finally { dom.window.close(); }
    }
    const missingHost = new JSDOM(String(html.source), { url: 'about:blank', runScripts: 'dangerously' });
    try {
      expect(missingHost.window.document.querySelector('[data-panel-error]')).not.toBeNull();
      expect(missingHost.window.document.querySelector('.app-shell')).toBeNull();
    } finally { missingHost.window.close(); }
  }, 30_000);
});
