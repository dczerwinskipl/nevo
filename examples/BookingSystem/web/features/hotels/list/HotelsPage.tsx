import { EmptyState } from '@nevo/ui';
import { Hotel } from 'lucide-react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { Page } from '../../../shared/page/Page';

export function HotelsPage() {
  const { t } = useTranslation();
  const { hotelId } = useHotel();

  return (
    <Page allHotels title={t('hotels.title')}>
      {hotelId ? null : (
        <EmptyState description={t('hotels.addFirst')} icon={Hotel} title={t('hotels.none')} variant="pane" />
      )}
    </Page>
  );
}
