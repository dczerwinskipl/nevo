import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { renderThemeBootstrapScript } from '@nevo/ui/design-system/theme-preference';
import { defineConfig, loadEnv } from 'vite';

import { nevoUiLive } from './live';
import { DEFAULT_THEME_PREFERENCE, THEME_STORAGE_KEY } from './shared/theme';

const PORT = 5190;

export default defineConfig(({ command, mode }) => {
  const env = loadEnv(mode, import.meta.dirname, '');
  const identity = env.IDENTITY_URL ?? 'https://localhost:7443';
  const apiBasePath = env.IAM_API_PATH ?? '/iam';

  return {
    root: 'admin',
    publicDir: false,
    // The bundle is served from a path the host chooses.
    base: command === 'build' ? './' : '/',
    // The dev server's root is the panel; the identity host loads the login entry from here too.
    resolve: {
      alias: [{ find: /^\/login\//, replacement: `${import.meta.dirname}/login/` }],
    },
    plugins: [
      command === 'serve' ? nevoUiLive(env.NEVO_UI_REPO) : undefined,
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
            injectTo: 'head-prepend' as const,
          },
        ],
      },
      {
        // What the admin block's host (or a static file) answers in production.
        name: 'dev-config',
        configureServer: (server) => {
          server.middlewares.use('/config.json', (_request, response) => {
            response.setHeader('content-type', 'application/json');
            response.end(JSON.stringify({ authority: identity, clientId: 'iam-admin', apiBasePath }));
          });
        },
      },
    ],
    server: {
      host: 'localhost',
      port: PORT,
      strictPort: true,
      // The login page is rendered by the identity host, so its assets need absolute URLs.
      origin: `http://localhost:${PORT}`,
      cors: { origin: identity },
      fs: { allow: [import.meta.dirname] },
    },
    build: { outDir: '../dist/admin', emptyOutDir: true },
  };
});
