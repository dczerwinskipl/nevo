import { defineMessages } from './i18n';

export const sharedMessages = defineMessages({
  en: {
    retry: 'Try again',
    hotel: { unnamed: 'Hotel …{{end}}' },
    openNavigation: 'Open navigation',
    panel: {
      back: 'Back: {{name}}',
      close: 'Close',
      width: 'Width of the panel',
      slow: 'This is taking longer than usual. Still waiting for an answer.',
    },
    location: 'Location',
    partlyUnknown: 'Not all rights could be checked. "Rooms" and "Hotels" may be missing in the menu.',
  },
  pl: {
    retry: 'Spróbuj ponownie',
    hotel: { unnamed: 'Hotel …{{end}}' },
    openNavigation: 'Otwórz nawigację',
    panel: {
      back: 'Wróć: {{name}}',
      close: 'Zamknij',
      width: 'Szerokość panelu',
      slow: 'To trwa dłużej niż zwykle. Jeszcze czekamy na odpowiedź.',
    },
    location: 'Położenie',
    partlyUnknown: 'Nie udało się sprawdzić wszystkich uprawnień. W menu może brakować miejsc „Pokoje” i „Hotele”.',
  },
});
