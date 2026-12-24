import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';
import { ScreenForm, TextField } from '../layout/ScreenForm';
import { Step } from '../layout/Step';
import { TextLink } from '../layout/TextLink';

export function ForgotPassword({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();
  const back = <TextLink href={screen.links.login}>{t('back')}</TextLink>;

  return screen.notice ? (
    <Step description={t('sent.description')} title={t('sent.title')}>
      {back}
    </Step>
  ) : (
    <Step description={t('forgot.description')} title={t('forgot.title')}>
      <ScreenForm screen={screen} submit={t('forgot.submit')}>
        <TextField autoComplete="username" label={t('forgot.userName')} name="UserName" />
      </ScreenForm>
      {back}
    </Step>
  );
}
