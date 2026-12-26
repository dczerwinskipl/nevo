import { useTranslation } from 'react-i18next';

import { isAppLocale, supportedLocales } from './i18n';

/** The props of `LanguageMenu` and `LanguageMenuItems`. */
export function useLanguageChoice() {
  const { t, i18n } = useTranslation();

  return {
    labels: { language: t('common.language'), changeLanguage: t('common.changeLanguage') },
    languages: supportedLocales.map((value) => ({ value, label: t(`common.${value}`) })),
    value: isAppLocale(i18n.language) ? i18n.language : supportedLocales[0],
    onValueChange: (locale: string) => void i18n.changeLanguage(locale),
  };
}
