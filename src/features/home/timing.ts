export interface MonthTiming {
  isCurrent: boolean;
  isPast: boolean;
  isFuture: boolean;
  daysInMonth: number;
  /** Includes today for the current month; 0 for past months; daysInMonth for future months. */
  daysLeft: number;
  /** Elapsed share of the month, 0..1: (daysInMonth - daysLeft) / daysInMonth. */
  frac: number;
}

/**
 * Timing for a 1-based `month` of `year`, relative to an injected `today` (local calendar date).
 * Does not read the clock.
 */
export function monthTiming(year: number, month: number, today: Date): MonthTiming {
  if (!Number.isInteger(month) || month < 1 || month > 12) {
    throw new RangeError(`month must be 1-12, got ${month}`);
  }
  const daysInMonth = new Date(year, month, 0).getDate();
  const monthIndex = year * 12 + (month - 1);
  const todayIndex = today.getFullYear() * 12 + today.getMonth();

  if (monthIndex < todayIndex) {
    return { isCurrent: false, isPast: true, isFuture: false, daysInMonth, daysLeft: 0, frac: 1 };
  }
  if (monthIndex > todayIndex) {
    return { isCurrent: false, isPast: false, isFuture: true, daysInMonth, daysLeft: daysInMonth, frac: 0 };
  }
  const daysLeft = daysInMonth - today.getDate() + 1;
  return {
    isCurrent: true,
    isPast: false,
    isFuture: false,
    daysInMonth,
    daysLeft,
    frac: (daysInMonth - daysLeft) / daysInMonth,
  };
}
