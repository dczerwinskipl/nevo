import { Button } from '@nevo/ui';
import { Copy } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';

export function CopyButton({ text }: { text: string }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);

  return (
    <Button
      leadingIcon={copied ? 'check' : Copy}
      size="sm"
      variant="secondary"
      onClick={() => void navigator.clipboard.writeText(text).then(() => setCopied(true))}
    >
      {t(copied ? 'mfa.copied' : 'mfa.copy')}
    </Button>
  );
}
