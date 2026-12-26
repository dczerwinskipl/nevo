import { defineMessages } from '../../shared/i18n';

export const passwordMessages = defineMessages({
  en: {
    forgot: {
      title: 'Forgot your password?',
      description: 'We will email you a link to set a new one.',
      userName: 'Username or email',
      submit: 'Send link',
    },
    sent: {
      title: 'Check your email',
      description: 'If this account exists, a link to set a new password is on its way.',
    },
    reset: {
      title: 'Set a new password',
      description: 'Your password needs {{rules}}.',
      password: 'New password',
      submit: 'Set password',
    },
    expired: {
      title: 'This link no longer works',
      description: 'It has expired or was already used. We can send you a new one.',
      submit: 'Get a new link',
    },
    rule: {
      length: 'at least {{count}} characters',
      uppercase: 'an uppercase letter',
      lowercase: 'a lowercase letter',
      digit: 'a digit',
      symbol: 'a symbol',
    },
    changed: {
      title: 'Password set',
      description: 'Use it from now on to sign in to your applications.',
      submit: 'Sign in',
    },
  },
  pl: {
    forgot: {
      title: 'Nie pamiętasz hasła?',
      description: 'Wyślemy Ci link do ustawienia nowego hasła.',
      userName: 'Nazwa użytkownika lub e-mail',
      submit: 'Wyślij link',
    },
    sent: {
      title: 'Sprawdź pocztę',
      description: 'Jeśli takie konto istnieje, link do ustawienia nowego hasła jest już w drodze.',
    },
    reset: {
      title: 'Ustaw nowe hasło',
      description: 'Hasło musi zawierać {{rules}}.',
      password: 'Nowe hasło',
      submit: 'Ustaw hasło',
    },
    expired: {
      title: 'Ten link już nie działa',
      description: 'Wygasł albo został już użyty. Możemy wysłać Ci nowy.',
      submit: 'Poproś o nowy link',
    },
    rule: {
      length: 'co najmniej {{count}} znaków',
      uppercase: 'wielką literę',
      lowercase: 'małą literę',
      digit: 'cyfrę',
      symbol: 'znak specjalny',
    },
    changed: {
      title: 'Hasło ustawione',
      description: 'Od teraz loguj się nim do swoich aplikacji.',
      submit: 'Zaloguj się',
    },
  },
});
