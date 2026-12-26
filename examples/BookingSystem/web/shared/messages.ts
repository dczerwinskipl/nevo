import { defineMessages } from './i18n';

export const sharedMessages = defineMessages({
  en: {
    retry: 'Try again',
    hotel: { unnamed: 'Hotel …{{end}}' },
    openNavigation: 'Open navigation',
    location: 'Location',
    partlyUnknown: 'Not all rights could be checked. "Rooms" and "Hotels" may be missing in the menu.',
  },
  pl: {
    retry: 'Spróbuj ponownie',
    hotel: { unnamed: 'Hotel …{{end}}' },
    openNavigation: 'Otwórz nawigację',
    location: 'Położenie',
    partlyUnknown: 'Nie udało się sprawdzić wszystkich uprawnień. W menu może brakować miejsc „Pokoje” i „Hotele”.',
  },
});
