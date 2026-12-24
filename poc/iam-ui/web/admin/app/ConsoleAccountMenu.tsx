import { AccountMenu, LanguageMenuItems, MenuSeparator, ThemeMenuItems } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { useLanguageChoice } from '../../shared/useLanguageChoice';
import { currentUserName, signOut } from '../shared/session';

export function ConsoleAccountMenu() {
  const { t } = useTranslation();
  const userName = currentUserName();

  return (
    <AccountMenu
      labels={{
        openMenu: t('account.openMenu', { name: userName }),
        menu: t('account.menu'),
        signOut: t('account.signOut'),
      }}
      userName={userName}
      onSignOut={signOut}
    >
      <LanguageMenuItems {...useLanguageChoice()} />
      <MenuSeparator />
      <ThemeMenuItems
        labels={{
          theme: t('theme.label'),
          light: t('theme.light'),
          dark: t('theme.dark'),
          system: t('theme.system'),
        }}
      />
    </AccountMenu>
  );
}
