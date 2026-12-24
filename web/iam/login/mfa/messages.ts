import { defineMessages } from '../../shared/i18n';

export const mfaMessages = defineMessages({
  en: {
    mfa: {
      title: 'Set up MFA',
      start: 'When you sign in, you will also enter a code from an app on your phone. Have it at hand.',
      description: 'When you sign in, you will also enter a code from an app on your phone.',
      haveCode: 'I have a code from an administrator',
      authorizationCode: 'Code from an administrator',
      add: 'Add the account to your authenticator app',
      apps: 'For example Google Authenticator or Microsoft Authenticator.',
      open: 'Open the app',
      showQr: 'Show the QR code',
      qr: 'QR code',
      key: 'Or enter this key:',
      copy: 'Copy',
      copied: 'Copied',
      enter: 'Enter the verification code',
      submit: 'Turn on MFA',
      again: 'Start again with a new QR code',
    },
    codes: {
      title: 'Recovery codes',
      description:
        'Each code lets you sign in once without your app. Save them now, they will not appear again.',
      download: 'Download',
      file: 'recovery-codes',
    },
  },
  pl: {
    mfa: {
      title: 'Skonfiguruj MFA',
      start: 'Przy logowaniu podasz też kod z aplikacji w telefonie. Przygotuj telefon.',
      description: 'Przy logowaniu podasz też kod z aplikacji w telefonie.',
      haveCode: 'Mam kod od administratora',
      authorizationCode: 'Kod od administratora',
      add: 'Dodaj konto w aplikacji uwierzytelniającej',
      apps: 'Na przykład Google Authenticator lub Microsoft Authenticator.',
      open: 'Otwórz aplikację',
      showQr: 'Pokaż kod QR',
      qr: 'Kod QR',
      key: 'Lub wprowadź klucz:',
      copy: 'Kopiuj',
      copied: 'Skopiowano',
      enter: 'Wprowadź kod weryfikacyjny',
      submit: 'Włącz MFA',
      again: 'Zacznij od nowa z nowym kodem QR',
    },
    codes: {
      title: 'Kody odzyskiwania',
      description:
        'Każdy kod pozwala raz zalogować się bez aplikacji. Zapisz je teraz, nie pojawią się ponownie.',
      download: 'Pobierz',
      file: 'kody-odzyskiwania',
    },
  },
});
