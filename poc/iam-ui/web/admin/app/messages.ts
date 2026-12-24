import { defineMessages } from '../../shared/i18n';
import { applicationsMessages } from '../features/applications/messages';
import { eventsMessages } from '../features/events/messages';
import { rolesMessages } from '../features/roles/messages';
import { accessMessages } from '../features/users/access/messages';
import { usersMessages } from '../features/users/messages';
import { madeUpMessages } from '../made-up';
import { sharedMessages } from '../shared/messages';

const appMessages = defineMessages({
  en: {
    signInFailed: 'Sign-in failed',
    noConsole: {
      title: 'This page is for administrators',
      description:
        'You are signed in as {{name}}. Open your applications at their own addresses. If you should have access here, ask an administrator.',
    },
    account: { openMenu: 'Open user menu for {{name}}', signOut: 'Sign out', menu: 'User menu' },
    navigation: {
      product: 'Product navigation',
      title: 'Application navigation',
      close: 'Close navigation',
      open: 'Open navigation',
    },
    theme: { label: 'Theme', light: 'Light', dark: 'Dark', system: 'System' },
  },
  pl: {
    signInFailed: 'Logowanie nie powiodło się',
    noConsole: {
      title: 'Ta strona jest dla administratorów',
      description:
        'Logowanie się udało, Twoje konto to {{name}}. Swoje aplikacje otwórz pod ich adresami. Jeśli potrzebujesz dostępu tutaj, poproś administratora.',
    },
    account: {
      openMenu: 'Otwórz menu użytkownika {{name}}',
      signOut: 'Wyloguj się',
      menu: 'Menu użytkownika',
    },
    navigation: {
      product: 'Nawigacja produktu',
      title: 'Nawigacja aplikacji',
      close: 'Zamknij nawigację',
      open: 'Otwórz nawigację',
    },
    theme: { label: 'Motyw', light: 'Jasny', dark: 'Ciemny', system: 'Systemowy' },
  },
});

export const messages = [
  sharedMessages,
  appMessages,
  usersMessages,
  accessMessages,
  rolesMessages,
  applicationsMessages,
  eventsMessages,
  madeUpMessages,
];
