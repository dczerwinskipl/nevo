import i18next from 'i18next';
import { initReactI18next } from 'react-i18next';

export const supportedLocales = ['en', 'pl'] as const;
export type AppLocale = (typeof supportedLocales)[number];
export const isAppLocale = (value: string | null): value is AppLocale =>
  supportedLocales.some((locale) => locale === value);

/** The language of the application as dates, times and the parts of react-aria need it. */
export const localeOf = (language: string) => (language === 'pl' ? 'pl-PL' : 'en-GB');

/** English sets the keys. Polish has the same ones and two more forms of every count. */
type Polish<Texts> = {
  [Key in keyof Texts]: Texts[Key] extends string ? string : Polish<Texts[Key]>;
} & {
  [Key in keyof Texts as Key extends `${infer Count}_other` ? `${Count}_${'few' | 'many'}` : never]: string;
};

/** The texts of one feature, kept next to its screens. */
export const defineMessages = <Texts extends object>(messages: {
  en: Texts;
  pl: Polish<NoInfer<Texts>>;
}): Record<AppLocale, object> => messages;

const LOCALE_STORAGE_KEY = 'nevo-booking.locale';

const shared = defineMessages({
  en: { common: { changeLanguage: 'Change language', language: 'Language', en: 'English', pl: 'Polski' } },
  pl: { common: { changeLanguage: 'Zmień język', language: 'Język', en: 'English', pl: 'Polski' } },
});

export function createI18n(features: readonly Record<AppLocale, object>[]) {
  const stored = localStorage.getItem(LOCALE_STORAGE_KEY);
  const browser = navigator.language.toLowerCase().startsWith('pl') ? 'pl' : 'en';
  const instance = i18next.createInstance();
  void instance.use(initReactI18next).init({
    resources: {},
    lng: isAppLocale(stored) ? stored : browser,
    fallbackLng: 'en',
    interpolation: { escapeValue: false },
    initAsync: false,
  });
  for (const texts of [shared, ...features]) {
    for (const locale of supportedLocales) {
      // Features can add to the same group of keys, for example `done`.
      instance.addResourceBundle(locale, 'translation', texts[locale], true);
    }
  }
  document.documentElement.lang = instance.language;
  instance.on('languageChanged', (locale) => {
    localStorage.setItem(LOCALE_STORAGE_KEY, locale);
    document.documentElement.lang = locale;
  });

  return instance;
}
