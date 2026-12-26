import { Button } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';
import { Step } from '../layout/Step';

export function PasswordChanged({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();

  return (
    <Step description={t('changed.description')} title={t('changed.title')}>
      <Button width="full" onClick={() => location.assign(screen.links.home)}>
        {t('changed.submit')}
      </Button>
    </Step>
  );
}
