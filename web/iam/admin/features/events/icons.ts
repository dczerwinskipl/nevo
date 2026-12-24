import type { IconGlyph } from '@nevo/ui';
import {
  AppWindow,
  CircleAlert,
  KeyRound,
  KeySquare,
  Lock,
  LogIn,
  LogOut,
  ScrollText,
  Shield,
  ShieldAlert,
  ShieldCheck,
  UserRound,
} from 'lucide-react';

import { refused } from './rules';

const icons: [RegExp, IconGlyph][] = [
  [/locked-out/, Lock],
  [refused, ShieldAlert],
  [/^operation/, CircleAlert],
  [/^authentication\.signed-out|sessions-revoked/, LogOut],
  [/^authentication/, LogIn],
  [/^mfa|mfa-reset/, ShieldCheck],
  [/password/, KeyRound],
  [/permission-granted|^iam\.permission/, KeySquare],
  [/role/, Shield],
  [/^client/, AppWindow],
  [/^account/, UserRound],
];

export const iconOf = (action: string) => icons.find(([match]) => match.test(action))?.[1] ?? ScrollText;
