import { defineMessages } from './i18n';

export const sharedMessages = defineMessages({
  en: {
    retry: 'Try again',
    notification: 'Notification',
    dismiss: 'Close',
    done: {
      unread: 'Done, but the present state could not be read',
    },
    noLongerAllowed: { title: 'You no longer have access to this', hint: 'An administrator can give it back.' },
    hotel: { unnamed: 'Hotel …{{end}}' },
    openNavigation: 'Open navigation',
    panel: {
      back: 'Back: {{name}}',
      close: 'Close',
      width: 'Width of the panel',
      slow: 'This is taking longer than usual. Still waiting for an answer.',
    },
    partlyUnknown: 'Not all rights could be checked. "Rooms" and "Hotels" may be missing in the menu.',
  },
  pl: {
    retry: 'Spróbuj ponownie',
    notification: 'Powiadomienie',
    dismiss: 'Zamknij',
    done: {
      unread: 'Zrobione, ale nie udało się odczytać obecnego stanu',
    },
    noLongerAllowed: { title: 'Nie masz już do tego dostępu', hint: 'Może go przywrócić administrator.' },
    hotel: { unnamed: 'Hotel …{{end}}' },
    openNavigation: 'Otwórz nawigację',
    panel: {
      back: 'Wróć: {{name}}',
      close: 'Zamknij',
      width: 'Szerokość panelu',
      slow: 'To trwa dłużej niż zwykle. Jeszcze czekamy na odpowiedź.',
    },
    partlyUnknown: 'Nie udało się sprawdzić wszystkich uprawnień. W menu może brakować miejsc „Pokoje” i „Hotele”.',
  },
});
