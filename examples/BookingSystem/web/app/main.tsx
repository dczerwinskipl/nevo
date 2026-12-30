import '../shared/app.css';

import { Alert, Button, StandaloneScreen, ThemeProvider, Typography } from '@nevo/ui';
import { QueryClientProvider } from '@tanstack/react-query';
import { RouterProvider } from '@tanstack/react-router';
import { StrictMode, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { I18nextProvider } from 'react-i18next';

import { createI18n } from '../shared/i18n';
import { DEFAULT_THEME_PREFERENCE, THEME_STORAGE_KEY } from '../shared/theme';
import { messages } from './messages';
import { createQueries } from './queries';
import { createBookingRouter } from './router';
import { start } from './start';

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

const title = () => (document.title = i18n.t('product'));
i18n.on('languageChanged', title);
title();

try {
  await start();
  render(
    <QueryClientProvider client={createQueries()}>
      <RouterProvider router={createBookingRouter()} />
    </QueryClientProvider>,
  );
} catch (error) {
  render(
    <StandaloneScreen
      brand={() => (
        <Typography as="span" variant="title-md">
          {i18n.t('product')}
        </Typography>
      )}
    >
      <div className="grid gap-6">
        <Alert role="alert" title={i18n.t('signInFailed')} tone="danger">
          {error instanceof Error ? error.message : String(error)}
        </Alert>
        {/* From the beginning: maybe not even the address of the identity host is known. */}
        <Button width="full" onClick={() => location.assign(document.baseURI)}>
          {i18n.t('retry')}
        </Button>
      </div>
    </StandaloneScreen>,
  );
}
