import { hotelsMessages } from '../features/hotels/messages';
import { newStayMessages } from '../features/new-stay/messages';
import { reservationsMessages } from '../features/reservations/messages';
import { roomsMessages } from '../features/rooms/messages';
import { defineMessages } from '../shared/i18n';
import { sharedMessages } from '../shared/messages';

const appMessages = defineMessages({
  en: {
    product: 'Room reservations',
    hotelSwitch: 'Change hotel: {{hotel}}',
    signInFailed: 'Sign-in failed',
    account: { openMenu: 'Open user menu for {{name}}', signOut: 'Sign out', menu: 'User menu' },
    navigation: {
      label: 'Main navigation',
      title: 'Application navigation',
      close: 'Close navigation',
    },
    theme: { label: 'Theme', light: 'Light', dark: 'Dark', system: 'System' },
    noAccess: {
      title: 'You have no access to reservations',
      hint: 'This account cannot see reservations or manage rooms or hotels. An administrator can give it the rights.',
    },
    unchecked: {
      title: 'Your rights could not be checked',
      hint: 'It is not known yet what this account may see. Try again in a moment.',
    },
    hotelsUnreadable: 'Could not load the hotels',
  },
  pl: {
    product: 'Rezerwacje pokoi',
    hotelSwitch: 'Zmień hotel: {{hotel}}',
    signInFailed: 'Logowanie nie powiodło się',
    account: {
      openMenu: 'Otwórz menu użytkownika {{name}}',
      signOut: 'Wyloguj się',
      menu: 'Menu użytkownika',
    },
    navigation: {
      label: 'Główna nawigacja',
      title: 'Nawigacja aplikacji',
      close: 'Zamknij nawigację',
    },
    theme: { label: 'Motyw', light: 'Jasny', dark: 'Ciemny', system: 'Jak w systemie' },
    noAccess: {
      title: 'Nie masz dostępu do rezerwacji',
      hint: 'To konto nie może przeglądać rezerwacji ani zarządzać pokojami ani hotelami. Uprawnienia może nadać administrator.',
    },
    unchecked: {
      title: 'Nie udało się sprawdzić uprawnień',
      hint: 'Nie wiadomo jeszcze, co to konto może zobaczyć. Spróbuj ponownie za chwilę.',
    },
    hotelsUnreadable: 'Nie udało się wczytać hoteli',
  },
});

export const messages = [
  sharedMessages,
  appMessages,
  newStayMessages,
  reservationsMessages,
  roomsMessages,
  hotelsMessages,
];
