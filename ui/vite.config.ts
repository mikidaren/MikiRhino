import { defineConfig } from 'vite';
import { viteSingleFile } from 'vite-plugin-singlefile';
import { uiBundleBudget } from './build/bundleBudget';
import { classicInline } from './build/classicInline';

export default defineConfig({
  base: './',
  plugins: [viteSingleFile(), classicInline(), uiBundleBudget()],
  build: { target: 'es2020', cssCodeSplit: false, sourcemap: false, modulePreload: false,
    rollupOptions: { output: { format: 'iife', inlineDynamicImports: true } } },
});
