import { Button, Typography } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

import type { LoginScreen } from '../contract';
import { Step } from '../layout/Step';
import { CopyButton } from './CopyButton';

function download(name: string, text: string) {
  const link = Object.assign(document.createElement('a'), {
    download: name,
    href: `data:text/plain;charset=utf-8,${encodeURIComponent(text)}`,
  });
  link.click();
}

export function RecoveryCodes({ screen }: { screen: LoginScreen }) {
  const { t } = useTranslation();
  const codes = screen.recoveryCodes ?? [];
  const text = codes.join('\n');

  return (
    <Step description={t('codes.description')} title={t('codes.title')}>
      <div className="grid gap-5">
        <ul className="m-0 grid list-none grid-cols-2 gap-x-6 gap-y-0.5 p-0">
          {codes.map((code) => (
            <li key={code}>
              <Typography as="code" variant="code-md">
                {code}
              </Typography>
            </li>
          ))}
        </ul>
        <div className="flex gap-2">
          <CopyButton text={text} />
          <Button
            leadingIcon="download"
            size="sm"
            variant="secondary"
            onClick={() => download(`${t('codes.file')}.txt`, text)}
          >
            {t('codes.download')}
          </Button>
        </div>
      </div>
      <Button width="full" onClick={() => location.assign(screen.links.continue)}>
        {t('continue')}
      </Button>
    </Step>
  );
}
