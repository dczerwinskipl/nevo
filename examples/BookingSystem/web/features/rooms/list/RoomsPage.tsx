import { useTranslation } from 'react-i18next';

import { Page } from '../../../shared/page/Page';

export function RoomsPage() {
  const { t } = useTranslation();

  return <Page title={t('rooms.title')} />;
}
