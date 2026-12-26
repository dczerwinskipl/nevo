import { BreadcrumbItem, Breadcrumbs } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

/** The page that another one belongs to. */
export interface Parent {
  name: string;
  onOpen: () => void;
}

export interface TrailProps {
  current: string;
  parents: Parent[];
}

export function Trail({ current, parents }: TrailProps) {
  const { t } = useTranslation();

  return (
    <Breadcrumbs label={t('location')}>
      {[
        ...parents.map(({ name, onOpen }, index) => (
          <BreadcrumbItem key={index} onPress={onOpen}>
            {name}
          </BreadcrumbItem>
        )),
        <BreadcrumbItem current key="current">
          {current}
        </BreadcrumbItem>,
      ]}
    </Breadcrumbs>
  );
}
