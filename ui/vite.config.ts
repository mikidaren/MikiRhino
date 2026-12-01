import { defineConfig } from 'vite';
import { viteSingleFile } from 'vite-plugin-singlefile';
import { uiBundleBudget } from './build/bundleBudget';

export default defineConfig({
  base: './',
  plugins: [viteSingleFile(), uiBundleBudget()],
  build: { target: 'es2020', cssCodeSplit: false, sourcemap: false },
});
