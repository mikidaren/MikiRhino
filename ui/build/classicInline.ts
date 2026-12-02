import type { Plugin } from 'vite';

/** WebView2 NavigateToString has an opaque origin: execute the bundled IIFE as a classic script. */
export function classicInline(): Plugin {
  return {
    name: 'miki-classic-inline', enforce: 'post', apply: 'build',
    generateBundle: {
      order: 'post',
      handler(_options, bundle) {
        const html = bundle['index.html'];
        if (!html || html.type !== 'asset') this.error('Missing embedded panel HTML.');
        let source = String(html.source);
        const scripts: string[] = [];
        source = source.replace(/<script\b[^>]*\btype=["']module["'][^>]*>([\s\S]*?)<\/script>/gi, (_tag, body: string) => {
          scripts.push(`<script>${body}</script>`); return '';
        });
        if (scripts.length !== 1) this.error('Expected one inline panel IIFE.');
        source = source.replace('</body>', () => `${scripts.join('')}\n  </body>`);
        if (/<script\b[^>]*(?:\bcrossorigin\b|\bsrc\s*=|\btype=["']module["'])/i.test(source))
          this.error('The embedded panel must use inline classic scripts only.');
        html.source = source;
      },
    },
  };
}
