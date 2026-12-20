import type { BookingStatus } from '../api/types';

export function money(amount: number, currency: string, compact = false) {
  return new Intl.NumberFormat(undefined, {
    style: 'currency',
    currency,
    maximumFractionDigits: compact || Number.isInteger(amount) ? 0 : 2,
    notation: compact && amount >= 10000 ? 'compact' : 'standard',
  }).format(amount);
}

const cache = new Map<string, Intl.DateTimeFormat>();
function fmt(timeZone: string, options: Intl.DateTimeFormatOptions) {
  const key = timeZone + JSON.stringify(options);
  let f = cache.get(key);
  if (!f) cache.set(key, (f = new Intl.DateTimeFormat(undefined, { timeZone, ...options })));
  return f;
}

/** All times are shown in the business's time zone, not the viewer's. */
export const time = (iso: string, tz: string) => fmt(tz, { hour: 'numeric', minute: '2-digit' }).format(new Date(iso));
export const date = (iso: string, tz: string) => fmt(tz, { weekday: 'short', month: 'short', day: 'numeric' }).format(new Date(iso));
export const longDate = (iso: string, tz: string) =>
  fmt(tz, { weekday: 'long', month: 'long', day: 'numeric', year: 'numeric' }).format(new Date(iso));
export const dateTime = (iso: string, tz: string) => `${date(iso, tz)} · ${time(iso, tz)}`;

/** yyyy-MM-dd of an instant in a time zone. */
export function dayKey(instant: Date | string, tz: string) {
  const parts = fmt(tz, { year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date(instant));
  const get = (t: string) => parts.find((p) => p.type === t)!.value;
  return `${get('year')}-${get('month')}-${get('day')}`;
}

/** Minutes since local midnight of an instant in a time zone. */
export function minutesOfDay(instant: string, tz: string) {
  const parts = fmt(tz, { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).formatToParts(new Date(instant));
  const get = (t: string) => Number(parts.find((p) => p.type === t)!.value);
  return get('hour') * 60 + get('minute');
}

export function addDays(key: string, days: number) {
  const d = new Date(`${key}T12:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

export function weekdayOf(key: string) {
  return new Date(`${key}T12:00:00Z`).getUTCDay();
}

export function formatDayKey(key: string, options: Intl.DateTimeFormatOptions = { weekday: 'short', month: 'short', day: 'numeric' }) {
  return new Intl.DateTimeFormat(undefined, { timeZone: 'UTC', ...options }).format(new Date(`${key}T12:00:00Z`));
}

export function duration(minutes: number) {
  if (minutes < 60) return `${minutes} min`;
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return m ? `${h} h ${m} min` : `${h} h`;
}

export const statusLabel: Record<BookingStatus, string> = {
  PendingPayment: 'Awaiting payment',
  Confirmed: 'Confirmed',
  Completed: 'Completed',
  Cancelled: 'Cancelled',
  NoShow: 'No-show',
  Expired: 'Expired',
};

export function initials(name: string) {
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((p) => p[0]!.toUpperCase())
    .join('');
}

export const weekdays = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
