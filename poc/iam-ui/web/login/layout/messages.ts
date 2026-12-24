import { defineMessages } from '../../shared/i18n';

export const layoutMessages = defineMessages({
  en: {
    continue: 'Continue',
    back: 'Back to sign in',
    error: {
      'sign-in-failed': 'Incorrect username or password, or the account is locked.',
      'request-failed': 'That did not work. Try again in a moment.',
      'password-not-changed':
        'The password was not set. It does not meet the rules, or the link has expired.',
      'enrollment-failed': 'Setup could not start. Enter the code from your administrator, or sign in again.',
      'code-not-accepted': 'Incorrect code. Try the next one.',
    },
  },
  pl: {
    continue: 'Kontynuuj',
    back: 'Powrót do logowania',
    error: {
      'sign-in-failed': 'Nieprawidłowe dane logowania albo konto jest zablokowane.',
      'request-failed': 'Nie udało się. Spróbuj ponownie za chwilę.',
      'password-not-changed': 'Hasło nie zostało ustawione. Nie spełnia wymagań albo link wygasł.',
      'enrollment-failed':
        'Nie udało się rozpocząć konfiguracji. Podaj kod od administratora albo zaloguj się ponownie.',
      'code-not-accepted': 'Nieprawidłowy kod. Spróbuj z następnym.',
    },
  },
});
