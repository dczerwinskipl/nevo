import { KeySquare, Shield } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { Entry, ScopeText, Section } from '../../../shared/page/Section';
import { useCatalog } from '../../roles/read-model';
import { AccessMenu, type AskedAccess } from '../change/AccessMenu';
import type { GivenAccess } from '../given';

/** The roles of a user, or the permissions given without one. */
export function GivenSection({
  action,
  changes,
  empty,
  items,
  onAsk,
  title,
}: {
  /** Gives another one. */
  action: ReactNode;
  /** The signed-in user may change them. */
  changes: boolean;
  empty: string;
  items: GivenAccess[];
  onAsk: (asked: AskedAccess) => void;
  title: string;
}) {
  const { t } = useTranslation();
  const catalog = useCatalog();

  return (
    <Section action={changes ? action : undefined} empty={items.length === 0 && empty} title={title}>
      {items.map((item) => (
        <Entry
          action={changes ? <AccessMenu access={item} name={item.name} onAsk={onAsk} /> : undefined}
          detail={<ScopeText scope={item.scope} />}
          icon={item.kind === 'role' ? Shield : KeySquare}
          key={item.sourceIds[0]}
          note={
            item.kind === 'permission'
              ? catalog.application(item.id)
              : item.restricted
                ? t('restricted')
                : undefined
          }
          title={item.name}
        />
      ))}
    </Section>
  );
}
