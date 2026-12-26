import { defineMessages } from '../../shared/i18n';

export const signInMessages = defineMessages({
  en: {
    login: {
      title: 'Sign in',
      to: 'To continue to {{application}}',
      description: 'Enter your account details.',
      userName: 'Username',
      password: 'Password',
      submit: 'Sign in',
      forgot: 'Forgot your password?',
    },
    code: {
      title: 'MFA verification',
      description: 'Enter the code from your authenticator app.',
      field: 'Verification code',
      other: 'Use a recovery code',
    },
    recovery: {
      title: 'Recovery code',
      description: 'Enter one of the codes you saved.',
      field: 'Recovery code',
      none: 'No codes? Contact your administrator.',
      other: 'Use your authenticator app',
    },
  },
  pl: {
    login: {
      title: 'Zaloguj się',
      to: 'Aby przejść do aplikacji {{application}}',
      description: 'Podaj dane swojego konta.',
      userName: 'Nazwa użytkownika',
      password: 'Hasło',
      submit: 'Zaloguj się',
      forgot: 'Nie pamiętasz hasła?',
    },
    code: {
      title: 'Weryfikacja MFA',
      description: 'Wprowadź kod z aplikacji uwierzytelniającej.',
      field: 'Kod weryfikacyjny',
      other: 'Użyj kodu odzyskiwania',
    },
    recovery: {
      title: 'Kod odzyskiwania',
      description: 'Wprowadź jeden z zapisanych kodów.',
      field: 'Kod odzyskiwania',
      none: 'Nie masz kodów? Skontaktuj się z administratorem.',
      other: 'Użyj aplikacji uwierzytelniającej',
    },
  },
});
