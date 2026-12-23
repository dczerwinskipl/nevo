/** Copied from SpecFlow `app/ThemeMenuItems.tsx`, unchanged. */
import {
  isThemePreference,
  MenuLabel,
  MenuRadioGroup,
  MenuRadioItem,
  useTheme,
  type ThemePreference,
} from '@nevo/ui';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';

/** Menu order: the two themes, then System. */
const themeLabels = {
  light: 'common.themeLight',
  dark: 'common.themeDark',
  system: 'common.themeSystem',
} as const satisfies Record<ThemePreference, string>;

export function ThemeMenuItems() {
  const { t } = useTranslation();
  const { preference, setPreference } = useTheme();
  const labelId = useId();

  return (
    <>
      <MenuLabel id={labelId}>{t('common.theme')}</MenuLabel>
      <MenuRadioGroup
        aria-labelledby={labelId}
        value={preference}
        onValueChange={(value) => {
          if (isThemePreference(value)) {
            setPreference(value);
          }
        }}
      >
        {(Object.keys(themeLabels) as ThemePreference[]).map((option) => (
          <MenuRadioItem key={option} value={option}>
            {t(themeLabels[option])}
          </MenuRadioItem>
        ))}
      </MenuRadioGroup>
    </>
  );
}
