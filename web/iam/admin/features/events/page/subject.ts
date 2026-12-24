import type { IconGlyph } from '@nevo/ui';
import { AppWindow, Shield } from 'lucide-react';

import { userIdOf } from '../../../shared/api/scope';
import type { AuditEntry } from '../read-model';
import type { Names } from '../useNames';

/** Whom or what an event is about: mostly a user, sometimes a role or an application. */
export interface Subject {
  name: string;
  userId?: string;
  /** There is a user to open; otherwise only the id says who it was. */
  opens: boolean;
  icon: IconGlyph;
}

type Lookup = Pick<Names, 'client' | 'role' | 'unnamed' | 'userName'>;

export function subjectOf({ action, actor, target }: AuditEntry, names: Lookup): Subject {
  const icon = action.startsWith('client.') ? AppWindow : Shield;
  // A change that failed has no target yet: the log knows only who tried.
  const userId = userIdOf(target ?? (actor && `${actor.kind}:${actor.id}`));
  if (userId) {
    const name = names.userName(userId);

    return { name: name ?? names.unnamed, userId, opens: Boolean(name), icon };
  }

  const id = target ?? '';
  const name = action.startsWith('client.')
    ? names.client(id)
    : action.startsWith('iam.role.')
      ? names.role(id)
      : id;

  return { name, opens: false, icon };
}

/** By a part of the name, or by an id that was pasted: whole or its visible start. */
export function matches({ name, userId }: Subject, query: string) {
  const wanted = query.trim().toLocaleLowerCase();

  return (
    name.toLocaleLowerCase().includes(wanted) || (wanted.length >= 8 && Boolean(userId?.startsWith(wanted)))
  );
}
