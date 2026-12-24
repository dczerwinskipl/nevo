import '../../shared/app.css';

import { Alert, Button, StandaloneScreen, ThemeProvider } from '@nevo/ui';
import { defaultNevoBrand } from '@nevo/ui/brand';
import { MutationCache, QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { RouterProvider } from '@tanstack/react-router';
import { StrictMode, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { I18nextProvider } from 'react-i18next';

import { ProductLogo } from '../../shared/ProductLogo';
import { createI18n } from '../../shared/i18n';
import { DEFAULT_THEME_PREFERENCE, THEME_STORAGE_KEY } from '../../shared/theme';
import { statusOf } from '../shared/api/http';
import { NotifyProvider } from '../shared/notify';
import { PRODUCT } from '../shared/product';
import { loadRights } from '../shared/rights';
import { ensureSession, isSignedOut, signIn } from '../shared/session';
import { NoAccess } from './NoAccess';
import { messages } from './messages';
import { createAdminRouter } from './router';
import { openSections } from './sections';

const i18n = createI18n(messages);
const root = createRoot(document.getElementById('root')!);
const render = (content: ReactNode) =>
  root.render(
    <StrictMode>
      <I18nextProvider i18n={i18n}>
        <ThemeProvider storageKey={THEME_STORAGE_KEY} defaultPreference={DEFAULT_THEME_PREFERENCE}>
          {content}
        </ThemeProvider>
      </I18nextProvider>
    </StrictMode>,
  );

/** The access token has expired: signing in again is silent while the session at IAM lasts. */
const onError = (error: Error) => {
  if (statusOf(error) === 401) {
    void signIn();
  }
};
const queries = new QueryClient({
  defaultOptions: { queries: { retry: false, staleTime: 30_000 } },
  mutationCache: new MutationCache({ onError }),
  queryCache: new QueryCache({ onError }),
});

document.title = PRODUCT;
if (isSignedOut()) {
  await signIn(document.baseURI);
} else {
  try {
    await ensureSession();
    await loadRights();
    render(
      <QueryClientProvider client={queries}>
        <NotifyProvider>
          {openSections().length ? <RouterProvider router={createAdminRouter()} /> : <NoAccess />}
        </NotifyProvider>
      </QueryClientProvider>,
    );
  } catch (error) {
    render(
      <StandaloneScreen
        brand={(size) => <ProductLogo name={PRODUCT} size={size} />}
        brandPrimary={defaultNevoBrand.coreColor}
      >
        <div className="grid gap-6">
          <Alert role="alert" title={i18n.t('signInFailed')} tone="danger">
            {error instanceof Error ? error.message : String(error)}
          </Alert>
          <Button width="full" onClick={() => void signIn(document.baseURI)}>
            {i18n.t('retry')}
          </Button>
        </div>
      </StandaloneScreen>,
    );
  }
}
