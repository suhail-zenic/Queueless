import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { ChevronLeft, ChevronRight } from 'lucide-react';
import { api, qs } from '../../api/client';
import type { Booking, Paged } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { Button, ErrorNote, PageHeader, Spinner, Toggle } from '../../components/ui';
import { addDays, dayKey, formatDayKey, minutesOfDay, time, weekdayOf } from '../../lib/format';
import { BookingDetails, useBusiness, useStaff } from './shared';

const START_HOUR = 8;
const END_HOUR = 21;
const HOUR_PX = 76;

export function CalendarPage() {
  const { isOwner } = useAuth();
  const { data: business } = useBusiness();
  const { data: staff } = useStaff();
  const tz = business?.timeZoneId ?? 'UTC';
  const today = dayKey(new Date(), tz);
  const [weekStart, setWeekStart] = useState(() => addDays(today, -((weekdayOf(today) + 6) % 7)));
  const [hidden, setHidden] = useState<string[]>([]);
  const [showCancelled, setShowCancelled] = useState(false);
  const [selected, setSelected] = useState<Booking | null>(null);
  const days = Array.from({ length: 7 }, (_, i) => addDays(weekStart, i));

  // Fetch with a day of slack on both sides, then bucket by local day in the business time zone.
  const { data, isLoading, error } = useQuery({
    queryKey: ['bookings', 'week', weekStart],
    queryFn: () =>
      api.get<Paged<Booking>>(`/api/bookings${qs({ from: `${addDays(weekStart, -1)}T00:00:00Z`, to: `${addDays(weekStart, 8)}T00:00:00Z`, pageSize: 500, ascending: true })}`),
    enabled: !!business,
  });

  const byDay = useMemo(() => {
    const map = new Map<string, Booking[]>();
    for (const b of data?.items ?? []) {
      if (hidden.includes(b.staffMemberId)) continue;
      if (!showCancelled && (b.status === 'Cancelled' || b.status === 'Expired')) continue;
      const key = dayKey(b.startsAt, tz);
      map.set(key, [...(map.get(key) ?? []), b]);
    }
    return map;
  }, [data, hidden, showCancelled, tz]);

  const nowMinutes = minutesOfDay(new Date().toISOString(), tz);
  const hours = Array.from({ length: END_HOUR - START_HOUR }, (_, i) => START_HOUR + i);

  return (
    <div className="page">
      <PageHeader
        title="Calendar"
        subtitle={`${formatDayKey(days[0], { month: 'long', day: 'numeric' })} – ${formatDayKey(days[6], { month: 'long', day: 'numeric', year: 'numeric' })}`}
        actions={
          <div className="row">
            <Button variant="secondary" onClick={() => setWeekStart(addDays(today, -((weekdayOf(today) + 6) % 7)))}>Today</Button>
            <div className="btn-group">
              <Button variant="secondary" aria-label="Previous week" icon={<ChevronLeft size={16} />} onClick={() => setWeekStart(addDays(weekStart, -7))} />
              <Button variant="secondary" aria-label="Next week" icon={<ChevronRight size={16} />} onClick={() => setWeekStart(addDays(weekStart, 7))} />
            </div>
          </div>
        }
      />

      <div className="filter-row">
        {isOwner && staff?.map((s) => {
          const on = !hidden.includes(s.id);
          return (
            <button
              key={s.id}
              className={`chip ${on ? 'chip-on' : ''}`}
              style={on ? { borderColor: s.color, background: `${s.color}14` } : undefined}
              onClick={() => setHidden(on ? [...hidden, s.id] : hidden.filter((id) => id !== s.id))}
            >
              <span className="chip-dot" style={{ background: s.color }} /> {s.name}
            </button>
          );
        })}
        <span className="spacer" />
        <Toggle checked={showCancelled} onChange={setShowCancelled} label="Show cancelled" />
      </div>

      <ErrorNote error={error} />
      {isLoading ? <Spinner /> : (
        <div className="calendar card">
          <div className="cal-head">
            <div />
            {days.map((d) => (
              <div key={d} className={`cal-day-head ${d === today ? 'is-today' : ''}`}>
                <span>{formatDayKey(d, { weekday: 'short' })}</span>
                <strong>{formatDayKey(d, { day: 'numeric' })}</strong>
              </div>
            ))}
          </div>
          <div className="cal-body" style={{ height: (END_HOUR - START_HOUR) * HOUR_PX }}>
            <div className="cal-hours">
              {hours.map((h) => (
                <span key={h} style={{ top: (h - START_HOUR) * HOUR_PX }}>{formatHour(h)}</span>
              ))}
            </div>
            {days.map((d) => (
              <div key={d} className={`cal-col ${d === today ? 'is-today' : ''}`}>
                {hours.map((h) => <div key={h} className="cal-line" style={{ top: (h - START_HOUR) * HOUR_PX }} />)}
                {d === today && nowMinutes > START_HOUR * 60 && nowMinutes < END_HOUR * 60 && (
                  <div className="cal-now" style={{ top: ((nowMinutes - START_HOUR * 60) / 60) * HOUR_PX }} />
                )}
                {layout(byDay.get(d) ?? [], tz).map(({ booking: b, top, height, lane, lanes }) => (
                  <button
                    key={b.id}
                    className={`cal-event status-${b.status} ${height < 44 ? 'compact' : ''}`}
                    style={{
                      top,
                      height,
                      left: `calc(${(lane / lanes) * 100}% + 3px)`,
                      width: `calc(${100 / lanes}% - 6px)`,
                      borderLeftColor: b.serviceColor,
                      background: `${b.serviceColor}1f`,
                    }}
                    onClick={() => setSelected(b)}
                    title={`${b.customerName} · ${b.serviceName} · ${b.staffName}`}
                  >
                    <strong>{b.customerName}</strong>
                    {height >= 44 && <span>{time(b.startsAt, tz)} · {b.serviceName}</span>}
                  </button>
                ))}
              </div>
            ))}
          </div>
        </div>
      )}

      {selected && <BookingDetails booking={selected} timeZone={tz} onClose={() => setSelected(null)} />}
    </div>
  );
}

function formatHour(h: number) {
  return new Intl.DateTimeFormat(undefined, { hour: 'numeric', timeZone: 'UTC' }).format(new Date(Date.UTC(2000, 0, 1, h)));
}

/** Positions events and splits overlapping ones (different staff at the same time) into lanes. */
function layout(bookings: Booking[], tz: string) {
  const items = bookings
    .map((booking) => {
      const start = minutesOfDay(booking.startsAt, tz);
      const end = start + (new Date(booking.endsAt).getTime() - new Date(booking.startsAt).getTime()) / 60000;
      return { booking, start, end };
    })
    .sort((a, b) => a.start - b.start);

  const placed: { booking: Booking; start: number; end: number; lane: number; group: number }[] = [];
  let group = 0;
  let groupEnd = -1;
  const laneEnds: number[] = [];
  for (const item of items) {
    if (item.start >= groupEnd) {
      group++;
      laneEnds.length = 0;
    }
    let lane = laneEnds.findIndex((end) => end <= item.start);
    if (lane === -1) lane = laneEnds.push(0) - 1;
    laneEnds[lane] = item.end;
    groupEnd = Math.max(groupEnd, item.end);
    placed.push({ ...item, lane, group });
  }
  const lanesPerGroup = new Map<number, number>();
  for (const p of placed) lanesPerGroup.set(p.group, Math.max(lanesPerGroup.get(p.group) ?? 0, p.lane + 1));

  return placed.map((p) => ({
    booking: p.booking,
    lane: p.lane,
    lanes: lanesPerGroup.get(p.group)!,
    top: ((Math.max(p.start, START_HOUR * 60) - START_HOUR * 60) / 60) * HOUR_PX,
    height: Math.max(24, ((Math.min(p.end, END_HOUR * 60) - Math.max(p.start, START_HOUR * 60)) / 60) * HOUR_PX - 2),
  }));
}
