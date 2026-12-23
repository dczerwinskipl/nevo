import './design.css';

import { ThemeProvider } from '@nevo/ui';
import { StrictMode, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { I18nextProvider } from 'react-i18next';

import { createI18n } from '../shared/i18n';
import { AccountPage, AccountsPage } from './console';
import { ApplicationPage, ApplicationsPage, EventsPage, RolePage, RolesPage } from './more';
import { AuthFrame, Forgot, MfaCode, MfaSetup, RecoveryCodeEntry, RecoveryCodes, SignIn } from './login';
import { lang, params } from './text';

const steps: Record<string, ReactNode> = {
  login: <SignIn />,
  'login-password': <SignIn company={false} />,
  'login-error': <SignIn failed />,
  code: <MfaCode />,
  'code-recovery': <RecoveryCodeEntry />,
  'mfa-setup': <MfaSetup />,
  recovery: <RecoveryCodes />,
  forgot: <Forgot />,
};
const pages: Record<string, ReactNode> = {
  accounts: <AccountsPage />,
  'accounts-add': <AccountsPage add />,
  'account-active': <AccountPage active tab="details" />,
  account: <AccountPage tab="details" />,
  'account-access': <AccountPage tab="access" />,
  'account-access-roles': <AccountPage access="roles" removed tab="access" />,
  'account-access-none': <AccountPage access="none" active tab="access" />,
  'account-signin': <AccountPage tab="sign-in" />,
  roles: <RolesPage />,
  role: <RolePage tab="permissions" />,
  'role-changed': <RolePage changed tab="permissions" />,
  'role-users': <RolePage tab="users" />,
  applications: <ApplicationsPage />,
  application: <ApplicationPage />,
  events: <EventsPage />,
  'account-reset': <AccountPage dialog tab="sign-in" />,
};

function Screen() {
  const name = params.get('s') ?? 'login';
  if (name in pages) {
    return pages[name];
  }

  return <AuthFrame>{steps[name]}</AuthFrame>;
}

localStorage.setItem('nevo-iam.locale', lang);
const theme = params.get('theme') === 'light' ? 'light' : 'dark';
localStorage.setItem('nevo-iam.design-theme', theme);
document.documentElement.dataset.nevoTheme = theme;
createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <I18nextProvider i18n={createI18n({ en: {}, pl: {} } as never)}>
      <ThemeProvider storageKey="nevo-iam.design-theme">
        <Screen />
      </ThemeProvider>
    </I18nextProvider>
  </StrictMode>,
);
