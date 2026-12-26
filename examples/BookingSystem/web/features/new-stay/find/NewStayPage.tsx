import { useTranslation } from 'react-i18next';

import { Page } from '../../../shared/page/Page';

export function NewStayPage() {
  const { t } = useTranslation();

  return <Page title={t('newStay.title')} />;
}
