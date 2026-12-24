import { Skeleton } from '@nevo/ui';
import { useTranslation } from 'react-i18next';

/** The place of rows that are on their way. */
export function LoadingRows({ rows = 5 }: { rows?: number }) {
  const { t } = useTranslation();

  return (
    <div aria-label={t('loading')} className="grid gap-6 py-3" role="status">
      {Array.from({ length: rows }, (_, index) => (
        <div className="flex items-center gap-3" key={index}>
          <Skeleton className="size-9 rounded-full" />
          <div className="grid flex-1 gap-2">
            <Skeleton className="h-3.5 w-40" />
            <Skeleton className="h-3 w-56 max-w-full" />
          </div>
        </div>
      ))}
    </div>
  );
}
