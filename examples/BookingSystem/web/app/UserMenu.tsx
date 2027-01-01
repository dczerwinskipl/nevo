import { AccountMenu, LanguageMenuItems, MenuSeparator, ThemeMenuItems } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import { currentUserName, signOut } from '../shared/session';
import { stepStore } from '../shared/step/steps';
import { useLanguageChoice } from '../shared/useLanguageChoice';

export function UserMenu() {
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
      onSignOut={() => {
        stepStore().clear();
        signOut();
      }}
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
