import { Badge, cn, InformationList, MenuItem, Typography } from '@nevo/ui';
import { Link } from '@tanstack/react-router';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

import { Avatar } from '../../../shared/Avatar';
import { useFormat } from '../../../shared/format';
import { RowMenu, rowLink } from '../../../shared/page/list';
import { actionKey, actionsFor, type UserAction } from '../action/actions';
import { signsIn, statusTone } from '../status';
import type { User } from '../read-model';
import { columns, shows } from './columns';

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
  // Deleting is on the page of the user only.
  const actions = actionsFor(user).filter((action) => action !== 'delete');

  return (
    <InformationList.Item className="py-2.5" interactive>
      <InformationList.Content>
        <div className={cn('grid min-w-0 grid-cols-1 gap-x-5 gap-y-1.5', columns)}>
          <div className="flex min-w-0 items-center gap-3">
            <Avatar name={user.name} />
            <div className="grid min-w-0 flex-1 grid-cols-1 gap-0.5">
              <Typography as="h2" className="truncate" variant="title-sm">
                <Link className={rowLink} params={{ userId: user.id }} to="/users/$userId">
                  {user.name}
                </Link>
              </Typography>
              <Typography className="truncate text-content-secondary" variant="body-sm">
                {user.email}
              </Typography>
            </div>
          </div>
          {shows.roles() ? (
            <Cell>
              {roles?.[0] ?? <span className="text-content-secondary">–</span>}
              {roles && roles.length > 1 ? (
                <span className="text-content-secondary"> +{roles.length - 1}</span>
              ) : null}
            </Cell>
          ) : null}
          {shows.events() ? (
            <Cell quiet>{user.lastSignIn ? format.ago(user.lastSignIn) : t('time.never')}</Cell>
          ) : null}
          <Cell quiet>
            {user.mfa ? (
              t('mfa.on')
            ) : signsIn(user) ? (
              <span className="text-status-attention">{t('mfa.off')}</span>
            ) : (
              '–'
            )}
          </Cell>
          {/* The normal status is quiet text; narrow rows leave it out. */}
          {user.status === 'active' ? (
            <Cell quiet>{t('status.active')}</Cell>
          ) : (
            <Badge className="ml-12 @min-[48rem]/page:ml-0" tone={statusTone[user.status]}>
              {t(`status.${user.status}`)}
            </Badge>
          )}
        </div>
      </InformationList.Content>
      <RowMenu name={user.name}>
        {actions.length
          ? actions.map((action) => (
              <MenuItem key={action} onSelect={() => onAction(action)}>
                {t(`action.${actionKey(action, user)}`)}
              </MenuItem>
            ))
          : null}
      </RowMenu>
    </InformationList.Item>
  );
}

/** Only wide rows have cells. */
const Cell = ({ children, quiet = false }: { children: ReactNode; quiet?: boolean }) => (
  <Typography
    as="div"
    className={cn('hidden truncate @min-[48rem]/page:block', quiet && 'text-content-secondary')}
    variant="body-sm"
  >
    {children}
  </Typography>
);
