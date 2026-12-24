import '../shared/app.css';

import { ThemeProvider } from '@nevo/ui';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { I18nextProvider } from 'react-i18next';

import { createI18n } from '../shared/i18n';
import { DEFAULT_THEME_PREFERENCE, THEME_STORAGE_KEY } from '../shared/theme';
import { readScreen } from './contract';
import { LoginApp } from './LoginApp';
import { messages, titles } from './messages';

const screen = readScreen();
const i18n = createI18n(messages);
const setTitle = () => {
  document.title = `${i18n.t(titles[screen.kind])} · ${screen.brand.name}`;
};
setTitle();
i18n.on('languageChanged', setTitle);

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <I18nextProvider i18n={i18n}>
      <ThemeProvider storageKey={THEME_STORAGE_KEY} defaultPreference={DEFAULT_THEME_PREFERENCE}>
        <LoginApp screen={screen} />
      </ThemeProvider>
    </I18nextProvider>
  </StrictMode>,
);
