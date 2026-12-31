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
    review: {
      presentValue: 'Present value: {{value}}',
      compare: 'Your entries are still here. Compare them with the present values and save again.',
      same: 'The present values are the same as yours. There is nothing to save.',
      added: 'Compare your entries with the present values. Nothing is saved until you press “{{action}}”.',
      confirmAgain: 'Look at the present state and confirm again.',
      kept: 'It cannot be saved. What you typed is still here.',
      discard: 'Use present values',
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
    review: {
      presentValue: 'Obecna wartość: {{value}}',
      compare: 'Twoje wpisy są zachowane. Porównaj je z obecnymi wartościami i zapisz ponownie.',
      same: 'Obecne wartości są takie same jak Twoje. Nie ma czego zapisywać.',
      added: 'Porównaj swoje wpisy z obecnymi wartościami. Nic nie zostanie zapisane, dopóki nie naciśniesz „{{action}}”.',
      confirmAgain: 'Sprawdź obecny stan i potwierdź ponownie.',
      kept: 'Nie można tego zapisać. Twoje wpisy są zachowane.',
      discard: 'Użyj obecnych wartości',
    },
    partlyUnknown: 'Nie udało się sprawdzić wszystkich uprawnień. W menu może brakować miejsc „Pokoje” i „Hotele”.',
  },
});
