import { Badge, cn, InformationList, MenuItem, OverflowMenu, Typography } from '@nevo/ui';
import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { Avatar } from '../../shared/Avatar';
import { useFormat } from '../../shared/format';
import { may } from '../../shared/rights';
import { useRoles } from '../roles/data';
import { useAccessOf } from './access/data';
import { actionKey, actionsFor, type UserAction } from './actions';
import type { User } from './data';
import { signsIn, statusTone } from './status';

/** The columns that need more than the right to see the accounts. */
export const shows = { roles: () => may('access', 'roles'), events: () => may('events') };

/** For `--user-columns` on the list. */
export const widths = () =>
  ['minmax(0,1fr)', shows.roles() && '9rem', shows.events() && '8.5rem', '5rem', '7rem']
    .filter(Boolean)
    .join(' ');

export const columns = '@min-[48rem]/page:grid-cols-(--user-columns) @min-[48rem]/page:items-center';

const wideOnly = 'hidden @min-[48rem]/page:block';

export function useRoleNames(users: User[]): ReadonlyMap<string, string[]> {
  const format = useFormat();
  const roles = useRoles();
  const access = useAccessOf(users.map(({ id }) => id));
  const names = new Map(roles.data?.map((role) => [role.roleId, format.role(role)]));

  return new Map(
    [...access].map(([id, { assignments }]) => [
      id,
      [...new Set(assignments.map(({ roleId }) => names.get(roleId) ?? roleId))],
    ]),
  );
}

export function UserRow({
  onAction,
  roles,
  user,
}: {
  onAction: (action: UserAction) => void;
  roles?: string[];
  user: User;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const actions = actionsFor(user);
  const quiet = cn('truncate text-content-secondary', wideOnly);

  return (
    <InformationList.Item className="py-2.5" interactive>
      <InformationList.Content>
        <div className={cn('grid min-w-0 grid-cols-1 gap-x-5 gap-y-1.5', columns)}>
          <div className="flex min-w-0 items-center gap-3">
            <Avatar name={user.name} />
            <div className="grid min-w-0 flex-1 grid-cols-1 gap-0.5">
              <Typography as="h2" className="truncate" variant="title-sm">
                {/* The whole row opens the user; the menu lies above this link. Row content takes no clicks by itself. */}
                <Link
                  className="pointer-events-auto outline-none after:absolute after:inset-0 after:rounded-control focus-visible:after:outline-2 focus-visible:after:outline-focus-ring"
                  params={{ userId: user.id }}
                  to="/users/$userId"
                >
                  {user.name}
                </Link>
              </Typography>
              <Typography className="truncate text-content-secondary" variant="body-sm">
                {user.email}
              </Typography>
            </div>
          </div>
          {shows.roles() ? (
            <Typography as="div" className={cn('truncate', wideOnly)} variant="body-sm">
              {roles?.[0] ?? <span className="text-content-secondary">–</span>}
              {roles && roles.length > 1 ? (
                <span className="text-content-secondary"> +{roles.length - 1}</span>
              ) : null}
            </Typography>
          ) : null}
          {shows.events() ? (
            <Typography as="div" className={quiet} variant="body-sm">
              {user.lastSignIn ? format.ago(user.lastSignIn) : t('time.never')}
            </Typography>
          ) : null}
          <Typography as="div" className={quiet} variant="body-sm">
            {user.mfa ? (
              t('mfa.on')
            ) : signsIn(user) ? (
              <span className="text-status-attention">{t('mfa.off')}</span>
            ) : (
              '–'
            )}
          </Typography>
          {/* The normal status is quiet text; narrow rows leave it out. */}
          {user.status === 'active' ? (
            <Typography as="div" className={quiet} variant="body-sm">
              {t('status.active')}
            </Typography>
          ) : (
            <Badge className="ml-12 @min-[48rem]/page:ml-0" tone={statusTone[user.status]}>
              {t(`status.${user.status}`)}
            </Badge>
          )}
        </div>
      </InformationList.Content>
      <InformationList.Trailing className="relative z-10 self-center">
        <div className="w-control-height-compact">
          {actions.length ? (
            <OverflowMenu label={user.name} size="sm" triggerLabel={t('actionsOf', { name: user.name })}>
              {actions
                .filter((action) => action !== 'delete')
                .map((action) => (
                  <MenuItem key={action} onSelect={() => onAction(action)}>
                    {t(`action.${actionKey(action, user)}`)}
                  </MenuItem>
                ))}
            </OverflowMenu>
          ) : null}
        </div>
      </InformationList.Trailing>
    </InformationList.Item>
  );
}
