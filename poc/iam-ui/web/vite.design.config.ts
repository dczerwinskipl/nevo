import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

/** The design mocks: fake data, no API. `npx vite -c vite.design.config.ts`, then `/?s=login-a&lang=pl&theme=dark`. */
export default defineConfig({
  root: 'design',
  base: './',
  plugins: [react(), tailwindcss()],
  server: { host: 'localhost', port: 5196, strictPort: true, fs: { allow: [import.meta.dirname] } },
  build: { outDir: '../dist/design', emptyOutDir: true },
});
