import tailwindcss from '@tailwindcss/vite';
import { renderThemeBootstrapScript } from '@nevo/ui/design-system/theme-preference';
import react from '@vitejs/plugin-react';
import { defineConfig, loadEnv } from 'vite';

import { DEFAULT_THEME_PREFERENCE, THEME_STORAGE_KEY } from './shared/theme';

const PORT = 7209;

/** Where the `microservices` setup of Aspire listens. A path belongs to one service, as in the container later. */
const SERVICES = {
  '/api/rooms': 'http://localhost:7211',
  '/api/hotels': 'http://localhost:7211',
  '/api/availability': 'http://localhost:7212',
  '/api/maintenance': 'http://localhost:7212',
  '/api/reservations': 'http://localhost:7213',
};

export default defineConfig(({ mode }) => {
  const identity = loadEnv(mode, import.meta.dirname, '').IDENTITY_URL ?? 'https://localhost:7204';

  return {
    publicDir: false,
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
            injectTo: 'head-prepend' as const,
          },
        ],
      },
      {
        // What a static file next to the page says in production.
        name: 'dev-config',
        configureServer: (server) => {
          server.middlewares.use('/config.json', (_request, response) => {
            response.setHeader('content-type', 'application/json');
            response.end(JSON.stringify({ authority: identity, clientId: 'booking' }));
          });
        },
      },
    ],
    server: { host: 'localhost', port: PORT, strictPort: true, proxy: SERVICES },
  };
});
