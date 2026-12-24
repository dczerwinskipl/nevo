import { Button, cn, Typography } from '@nevo/ui';
import { Smartphone } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { renderSVG } from 'uqr';

import { Quiet } from '../layout/Step';
import { SwitchView } from '../layout/TextLink';
import { CopyButton } from './CopyButton';

/** The ways to put the account into the authenticator app: open it, scan the code or type the key. */
export function AddToApp({ sharedKey, uri }: { sharedKey: string; uri: string }) {
  const { t } = useTranslation();
  const [scan, setScan] = useState(false);
  const key = sharedKey.toUpperCase();

  return (
    <>
      {/* On a phone the app opens from the button: there is nothing to scan the code with. */}
      <div className="grid gap-2 sm:hidden">
        <Button
          leadingIcon={Smartphone}
          variant="secondary"
          width="full"
          onClick={() => location.assign(uri)}
        >
          {t('mfa.open')}
        </Button>
        {scan ? null : <SwitchView onPress={() => setScan(true)}>{t('mfa.showQr')}</SwitchView>}
      </div>
      <div className="grid items-start gap-4 sm:grid-cols-[10rem_minmax(0,1fr)]">
        <div
          aria-label={t('mfa.qr')}
          className={cn('size-40 rounded-control bg-white p-2 [&>svg]:block', !scan && 'max-sm:hidden')}
          dangerouslySetInnerHTML={{ __html: renderSVG(uri, { border: 0 }) }}
          role="img"
        />
        <div className="grid justify-items-start gap-2">
          <Quiet>{t('mfa.key')}</Quiet>
          <Typography
            as="code"
            className="max-w-40 text-content-primary [overflow-wrap:anywhere]"
            data-testid="shared-key"
            variant="code-md"
          >
            {key}
          </Typography>
          <CopyButton text={key.replace(/\s/g, '')} />
        </div>
      </div>
    </>
  );
}
