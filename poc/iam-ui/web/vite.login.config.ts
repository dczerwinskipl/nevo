import { renderThemeBootstrapScript } from '@nevo/ui/design-system/theme-preference';
import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

import { DEFAULT_THEME_PREFERENCE, THEME_STORAGE_KEY } from './shared/theme';

/**
 * Compiles the default login pages into NEvo.Iam.Identity, which embeds them. The output is committed,
 * so a .NET build needs no Node.
 */
export default defineConfig({
  root: 'login',
  publicDir: false,
  // IAM puts the address of these files into <base>.
  base: './',
  plugins: [
    react(),
    tailwindcss(),
    {
      name: 'theme-bootstrap',
      transformIndexHtml: () => [
        {
          tag: 'script',
          children: renderThemeBootstrapScript({
              storageKey: THEME_STORAGE_KEY,
              defaultPreference: DEFAULT_THEME_PREFERENCE,
            }),
          injectTo: 'head' as const,
        },
      ],
    },
  ],
  build: {
    outDir: '../../../../src/NEvo.Iam.Identity/Login/Template',
    emptyOutDir: true,
  },
});
