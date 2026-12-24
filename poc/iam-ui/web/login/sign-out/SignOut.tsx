import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';
import { ScreenForm } from '../layout/ScreenForm';
import { Step } from '../layout/Step';

export function SignOut({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();

  return (
    <Step description={t('logout.description')} title={t('logout.title')}>
      <ScreenForm screen={screen} submit={t('logout.submit')} />
    </Step>
  );
}
