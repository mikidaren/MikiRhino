import { gzipSync } from 'node:zlib';
import type { Plugin } from 'vite';

// Decimal KB is deliberately stricter than 70 KiB. Equality must fail the gate.
export const maximumUiGzipBytes = 70_000;
export function requireUiGzipBudget(bytes: number): void {
  if (bytes >= maximumUiGzipBytes) throw new Error(`UI gzip budget exceeded: ${bytes} bytes; must be < ${maximumUiGzipBytes}.`);
}

/** Run after single-file inlining, against the exact HTML that Vite will write. */
export function uiBundleBudget(): Plugin {
  return {
    name: 'miki-ui-bundle-budget', enforce: 'post', apply: 'build',
    generateBundle: {
      order: 'post',
      handler(_options, bundle) {
        const files = Object.values(bundle);
        const html = files[0];
        if (files.length !== 1 || html.type !== 'asset' || html.fileName !== 'index.html' || !html.source.length)
          this.error('The embedded UI must contain exactly one nonempty index.html.');
        const bytes = gzipSync(html.source).length;
        requireUiGzipBudget(bytes);
        this.info(`Single-file UI gzip: ${bytes} / < ${maximumUiGzipBytes} bytes`);
      },
    },
  };
}
