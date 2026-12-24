import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';
import { PasswordField, ScreenForm, TextField } from '../layout/ScreenForm';
import { Step } from '../layout/Step';
import { TextLink } from '../layout/TextLink';

export function SignIn({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();
  const { application } = screen;

  return (
    <Step
      description={application ? t('login.to', { application }) : t('login.description')}
      title={t('login.title')}
    >
      <ScreenForm screen={screen} submit={t('login.submit')}>
        <TextField autoComplete="username" label={t('login.userName')} name="UserName" />
        <div className="grid justify-items-start gap-2">
          <PasswordField autoComplete="current-password" label={t('login.password')} />
          <TextLink href={screen.links.forgotPassword}>{t('login.forgot')}</TextLink>
        </div>
      </ScreenForm>
    </Step>
  );
}
