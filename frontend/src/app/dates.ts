import { useEffect, useState } from 'react';

/** A local calendar key; match query dates and kickoff times remain UTC. */
export function localDateKey(now: Date): string {
  return `${String(now.getFullYear()).padStart(4, '0')}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

function adjacentDate(date: string, days: number): string {
  const value = new Date(`${date}T00:00:00Z`);
  value.setUTCDate(value.getUTCDate() + days);
  return value.toISOString().slice(0, 10);
}

export function relativeDateLabel(date: string, today: string): string | undefined {
  if (date === today) return 'Today';
  if (date === adjacentDate(today, 1)) return 'Tomorrow';
  if (date === adjacentDate(today, -1)) return 'Yesterday';
  return undefined;
}

export function dateBoxLabel(date: string, today: string, locale?: string): string {
  return relativeDateLabel(date, today) ?? new Date(`${date}T00:00:00Z`).toLocaleDateString(locale, {
    year: 'numeric', month: '2-digit', day: '2-digit', timeZone: 'UTC',
  });
}

export function useLocalCalendarDate(): string {
  const [today, setToday] = useState(() => localDateKey(new Date()));
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout>;
    function refresh() {
      clearTimeout(timer);
      const now = new Date();
      setToday(localDateKey(now));
      const midnight = new Date(now);
      midnight.setHours(24, 0, 0, 0);
      // Calendar midnight handles 23/25-hour days. Recheck clock/timezone changes too.
      timer = setTimeout(refresh, Math.min(60_000, Math.max(1, midnight.getTime() - now.getTime())));
    }
    refresh();
    window.addEventListener('focus', refresh);
    window.addEventListener('pageshow', refresh);
    document.addEventListener('visibilitychange', refresh);
    return () => {
      clearTimeout(timer);
      window.removeEventListener('focus', refresh);
      window.removeEventListener('pageshow', refresh);
      document.removeEventListener('visibilitychange', refresh);
    };
  }, []);
  return today;
}
