import i18next from 'i18next';
import { initReactI18next } from 'react-i18next';

export const supportedLocales = ['en', 'pl'] as const;
export type AppLocale = (typeof supportedLocales)[number];
export const isAppLocale = (value: string | null): value is AppLocale =>
  supportedLocales.some((locale) => locale === value);

const LOCALE_STORAGE_KEY = 'nevo-iam.locale';

/** The texts of the parts copied from SpecFlow, under the same keys. */
const shared: Record<AppLocale, object> = {
  en: {
    common: {
      changeLanguage: 'Change language',
      language: 'Language',
      english: 'English',
      polish: 'Polski',
      theme: 'Theme',
      themeLight: 'Light',
      themeDark: 'Dark',
      themeSystem: 'System',
    },
    account: { openMenu: 'Open user menu for {{name}}', signOut: 'Sign out', menu: 'User menu' },
    navigation: { product: 'Product navigation', title: 'Application navigation', close: 'Close navigation', open: 'Open navigation' },
  },
  pl: {
    common: {
      changeLanguage: 'Zmień język',
      language: 'Język',
      english: 'English',
      polish: 'Polski',
      theme: 'Motyw',
      themeLight: 'Jasny',
      themeDark: 'Ciemny',
      themeSystem: 'Systemowy',
    },
    account: {
      openMenu: 'Otwórz menu użytkownika {{name}}',
      signOut: 'Wyloguj się',
      menu: 'Menu użytkownika',
    },
    navigation: { product: 'Nawigacja produktu', title: 'Nawigacja aplikacji', close: 'Zamknij nawigację', open: 'Otwórz nawigację' },
  },
};

export function createI18n(messages: Record<AppLocale, object>) {
  const stored = localStorage.getItem(LOCALE_STORAGE_KEY);
  const browser = navigator.language.toLowerCase().startsWith('pl') ? 'pl' : 'en';
  const translation = (locale: AppLocale) => ({ ...shared[locale], ...messages[locale] });
  const instance = i18next.createInstance();
  void instance.use(initReactI18next).init({
    resources: {
      en: { translation: translation('en') },
      pl: { translation: translation('pl') },
    },
    lng: isAppLocale(stored) ? stored : browser,
    fallbackLng: 'en',
    interpolation: { escapeValue: false },
    initAsync: false,
  });
  document.documentElement.lang = instance.language;
  instance.on('languageChanged', (locale) => {
    localStorage.setItem(LOCALE_STORAGE_KEY, locale);
    document.documentElement.lang = locale;
  });

  return instance;
}
