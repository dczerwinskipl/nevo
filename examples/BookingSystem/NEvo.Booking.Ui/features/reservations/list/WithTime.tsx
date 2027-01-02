import { useTranslation } from 'react-i18next';

import type { RowStateKey } from './rowState';

/** A text of which only the time has a colour. `{{time}}` of the text says where it stands. */
export function WithTime({ textKey, time }: { textKey: RowStateKey; time?: string }) {
  const { t } = useTranslation();
  const [before, after] = t(textKey, { time: '\u0000' }).split('\u0000');

  return (
    <>
      {before}
      {time === undefined ? null : <span className="font-semibold text-status-attention tabular-nums">{time}</span>}
      {after}
    </>
  );
}
