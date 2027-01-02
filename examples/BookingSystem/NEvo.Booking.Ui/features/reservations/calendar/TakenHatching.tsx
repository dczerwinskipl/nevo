import { type CalendarDate, startOfWeek } from '@internationalized/date';
import { useContext, useId } from 'react';
import { RangeCalendarStateContext } from 'react-aria-components';

/** The side of the square the stripes repeat in, in px: whole pixels, so the lines stay even. */
const TILE = 7;

/** One 1 px line from corner to corner, with the two ends of its neighbours, so that the tiles join. */
const STRIPE = `M-1,1 l2,-2 M0,${TILE} l${TILE},-${TILE} M${TILE - 1},${TILE + 1} l2,-2`;

function useHatch() {
  const id = `hatch-${useId().replace(/[^a-zA-Z0-9]/g, '')}`;
  const pattern = (
    <defs>
      <pattern height={TILE} id={id} patternUnits="userSpaceOnUse" width={TILE}>
        <path d={STRIPE} stroke="var(--color-content-muted)" strokeOpacity={0.38} strokeWidth={1} />
      </pattern>
    </defs>
  );

  return { fill: `url(#${id})`, pattern };
}

/**
 * The taken nights of the shown weeks. Neighbouring nights of a week are one rectangle, so that no seam shows between
 * them.
 */
export function hatchRuns(taken: ReadonlySet<string>, first: CalendarDate, weeks: number) {
  const runs: { row: number; column: number; length: number }[] = [];
  for (let index = 0; index < weeks * 7; index++) {
    if (!taken.has(first.add({ days: index }).toString())) continue;

    const row = Math.floor(index / 7);
    const column = index % 7;
    const last = runs.at(-1);
    if (last && last.row === row && last.column + last.length === column) last.length++;
    else runs.push({ row, column, length: 1 });
  }

  return runs;
}

interface TakenHatchingProps {
  /** Nights that others have, `yyyy-MM-dd`. */
  taken: ReadonlySet<string>;
  weeks: number;
  rowHeight: number;
  rowGap: number;
}

/**
 * The hatching of all taken nights on the screen, drawn as one picture over the grid: there is one pattern with one
 * beginning, so the stripes run on from a night to the next and from a week to the next. It lies above the fill of
 * the cells and below their numbers. It goes inside the calendar, in a box that ends where the grid ends.
 */
export function TakenHatching({ taken, weeks, rowHeight, rowGap }: TakenHatchingProps) {
  const state = useContext(RangeCalendarStateContext);
  const { fill, pattern } = useHatch();

  if (!state || !taken.size) return null;

  const first = startOfWeek(state.visibleRange.start, 'en-GB', 'mon');
  const pitch = rowHeight + rowGap;
  const runs = hatchRuns(taken, first, weeks);

  return (
    <svg
      aria-hidden
      className="pointer-events-none absolute inset-x-0 z-[1] w-full"
      // The grid also has the gap after its last row.
      style={{ bottom: rowGap, height: weeks * pitch - rowGap }}
    >
      {pattern}
      {runs.map(({ row, column, length }) => (
        <rect
          fill={fill}
          height={rowHeight}
          key={`${row}-${column}`}
          width={`${(length * 100) / 7}%`}
          x={`${(column * 100) / 7}%`}
          y={row * pitch}
        />
      ))}
    </svg>
  );
}

/** The same stripes in a small square, for the key under the calendar. */
export function HatchingKey() {
  const { fill, pattern } = useHatch();

  return (
    <svg aria-hidden className="h-3 w-4 rounded-sm">
      {pattern}
      <rect fill={fill} height="100%" width="100%" />
    </svg>
  );
}
