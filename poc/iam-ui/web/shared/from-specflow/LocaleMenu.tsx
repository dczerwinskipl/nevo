/** Copied from SpecFlow `i18n/LocaleMenu.tsx`; the locale comes from i18next instead of its provider. */
import {
  Button,
  Menu,
  MenuContent,
  MenuLabel,
  MenuRadioGroup,
  MenuRadioItem,
  MenuTrigger,
} from '@nevo/ui';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';

import { isAppLocale, supportedLocales, type AppLocale } from '../i18n';

const localeLabels = {
  en: 'common.english',
  pl: 'common.polish',
} as const satisfies Record<AppLocale, string>;

export function LocaleMenuItems() {
  const { t, i18n } = useTranslation();
  const labelId = useId();

  return (
    <>
      <MenuLabel id={labelId}>{t('common.language')}</MenuLabel>
      <MenuRadioGroup
        aria-labelledby={labelId}
        value={i18n.language}
        onValueChange={(value) => void i18n.changeLanguage(value)}
      >
        {supportedLocales.map((option) => (
          <MenuRadioItem key={option} value={option}>
            {t(localeLabels[option])}
          </MenuRadioItem>
        ))}
      </MenuRadioGroup>
    </>
  );
}

export function StandaloneLocaleMenu() {
  const { t, i18n } = useTranslation();

  return (
    <Menu>
      <MenuTrigger asChild>
        <Button
          aria-description={t('common.changeLanguage')}
          size="sm"
          trailingIcon="chevron-down"
          variant="ghost"
        >
          {t(localeLabels[isAppLocale(i18n.language) ? i18n.language : 'en'])}
        </Button>
      </MenuTrigger>
      <MenuContent align="end" aria-label={t('common.language')}>
        <LocaleMenuItems />
      </MenuContent>
    </Menu>
  );
}
