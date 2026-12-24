import type { IconGlyph } from '@nevo/ui';
import type { ReactNode } from 'react';

import { LoadingRows } from './LoadingRows';
import { NothingHere } from './NothingHere';
import { Page, type PageProps } from './Page';
import type { Parent } from './Trail';
import { useBack } from './useBack';

/** A page about one thing: a user, a role, an application. */
export function DetailPage({
  actions,
  children,
  content,
  error,
  missing,
  name = '…',
  onRetry,
  parent,
  pending,
  title,
}: {
  actions?: PageProps['header']['actions'];
  /** The dialogs of the page. */
  children?: ReactNode;
  /** Left out until there is something to show. */
  content: ReactNode;
  error: Error | null;
  /** Said when nothing has this address. */
  missing: { icon: IconGlyph; title: string };
  /** The last step of the trail. */
  name?: string;
  onRetry: () => unknown;
  /** `crumb` when the trail calls it something else than the way back does. */
  parent: Parent & { crumb?: string };
  pending: boolean;
  title: string;
}) {
  const back = useBack(parent);

  return (
    <Page
      back={back}
      contentClassName="py-6"
      error={error}
      header={{ actions, as: 'span', title }}
      trail={{ current: name, parents: [{ name: parent.crumb ?? parent.name, onOpen: parent.onOpen }] }}
      onRetry={onRetry}
    >
      {content ?? (pending ? <LoadingRows /> : <NothingHere {...missing} parent={parent} />)}
      {children}
    </Page>
  );
}
