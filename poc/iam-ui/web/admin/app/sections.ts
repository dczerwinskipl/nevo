import type { IconGlyph } from '@nevo/ui';
import { AppWindow, ScrollText, Shield, UserRound } from 'lucide-react';

import { may, type Right } from '../shared/rights';

const sections = [
  { to: '/users', label: 'users', icon: 'users', needs: ['users'] },
  { to: '/applications', label: 'applications', icon: AppWindow, needs: ['applications'] },
  { to: '/roles', label: 'roles', icon: Shield, needs: ['roles', 'permissions'] },
  { to: '/events', label: 'events', icon: ScrollText, needs: ['events'] },
] as const satisfies readonly {
  to: string;
  label: string;
  icon: IconGlyph;
  needs: readonly Right[];
}[];

const profile = { to: '/profile', label: 'profile.title', icon: UserRound } as const;

/** What the signed-in user can open. Everybody has the profile in the account menu; it is here for those who have nothing else. */
export function openSections() {
  const open = sections.filter(({ needs }) => may(...needs));

  return open.length ? open : [profile];
}
