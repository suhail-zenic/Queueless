import { useState } from 'react';
import { formatDayKey, money } from '../lib/format';

/*
 * Small hand-rolled SVG charts (no chart library). Colors come from CSS custom properties
 * (--series-1/2 are validated categorical slots), each chart has one y-axis, and every mark
 * has a hover tooltip with exact values.
 */

interface DailyPoint {
  date: string;
  booked: number;
  cancelled: number;
  revenue: number;
}

const W = 640;
const H = 220;
const PAD = { top: 12, right: 8, bottom: 26, left: 34 };

function niceMax(value: number) {
  if (value <= 0) return 1;
  const pow = 10 ** Math.floor(Math.log10(value));
  const n = value / pow;
  const step = n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10;
  return step * pow;
}

/** Stacked daily bars: kept appointments + cancellations, with "today" marked. */
export function BookingsChart({ data, today }: { data: DailyPoint[]; today: string }) {
  const [hover, setHover] = useState<number | null>(null);
  const max = niceMax(Math.max(...data.map((d) => d.booked + d.cancelled)));
  const innerW = W - PAD.left - PAD.right;
  const innerH = H - PAD.top - PAD.bottom;
  const slot = innerW / data.length;
  const barW = Math.min(18, slot * 0.62);
  const y = (v: number) => PAD.top + innerH - (v / max) * innerH;
  const ticks = [0, max / 2, max];
  const h = hover !== null ? data[hover] : null;
  const todayIndex = data.findIndex((d) => d.date === today);

  return (
    <div className="chart">
      <div className="chart-legend">
        <span><i style={{ background: 'var(--series-1)' }} /> Kept</span>
        <span><i style={{ background: 'var(--series-2)' }} /> Cancelled</span>
      </div>
      <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label="Bookings per day for the last two weeks and the next week" onMouseLeave={() => setHover(null)}>
        {ticks.map((t) => (
          <g key={t}>
            <line x1={PAD.left} x2={W - PAD.right} y1={y(t)} y2={y(t)} className="grid" />
            <text x={PAD.left - 8} y={y(t) + 4} textAnchor="end" className="axis">{t}</text>
          </g>
        ))}
        {data.map((d, i) => {
          const cx = PAD.left + slot * i + slot / 2;
          const kept = d.booked;
          const total = d.booked + d.cancelled;
          const isToday = d.date === today;
          const future = d.date > today;
          return (
            <g key={d.date} onMouseEnter={() => setHover(i)} opacity={hover === null || hover === i ? 1 : 0.55}>
              <rect x={PAD.left + slot * i} y={PAD.top} width={slot} height={innerH} fill="transparent" />
              {kept > 0 && (
                <rect x={cx - barW / 2} y={y(kept)} width={barW} height={y(0) - y(kept)} rx={4} fill="var(--series-1)" opacity={future ? 0.55 : 1} />
              )}
              {d.cancelled > 0 && (
                <rect x={cx - barW / 2} y={y(total)} width={barW} height={Math.max(0, y(kept) - y(total) - (kept > 0 ? 2 : 0))} rx={3} fill="var(--series-2)" />
              )}
              {(isToday || (i % 3 === 0 && Math.abs(i - todayIndex) > 1)) && (
                <text x={cx} y={H - 8} textAnchor="middle" className={`axis ${isToday ? 'axis-strong' : ''}`}>
                  {isToday ? 'Today' : formatDayKey(d.date, { month: 'short', day: 'numeric' })}
                </text>
              )}
            </g>
          );
        })}
        <line x1={PAD.left} x2={W - PAD.right} y1={y(0)} y2={y(0)} className="baseline" />
      </svg>
      {h && (
        <div className="chart-tip" style={{ left: `${((PAD.left + slot * hover! + slot / 2) / W) * 100}%` }}>
          <strong>{formatDayKey(h.date)}</strong>
          <span>{h.booked} kept · {h.cancelled} cancelled</span>
        </div>
      )}
    </div>
  );
}

/** Daily revenue as a single line with a crosshair. */
export function RevenueChart({ data, currency, today }: { data: DailyPoint[]; currency: string; today: string }) {
  const [hover, setHover] = useState<number | null>(null);
  const max = niceMax(Math.max(...data.map((d) => d.revenue)));
  const innerW = W - PAD.left - PAD.right - 12;
  const innerH = H - PAD.top - PAD.bottom;
  const x = (i: number) => PAD.left + 12 + (innerW * i) / Math.max(1, data.length - 1);
  const y = (v: number) => PAD.top + innerH - (v / max) * innerH;
  const todayIndex = data.findIndex((d) => d.date === today);
  const line = data.map((d, i) => `${i ? 'L' : 'M'}${x(i)},${y(d.revenue)}`).join('');
  const area = `${line}L${x(data.length - 1)},${y(0)}L${x(0)},${y(0)}Z`;
  const h = hover !== null ? data[hover] : null;

  return (
    <div className="chart">
      <svg
        viewBox={`0 0 ${W} ${H}`}
        role="img"
        aria-label="Booked revenue per day"
        onMouseLeave={() => setHover(null)}
        onMouseMove={(e) => {
          const box = e.currentTarget.getBoundingClientRect();
          const px = ((e.clientX - box.left) / box.width) * W;
          setHover(Math.max(0, Math.min(data.length - 1, Math.round(((px - x(0)) / innerW) * (data.length - 1)))));
        }}
      >
        <defs>
          <linearGradient id="rev-fill" x1="0" x2="0" y1="0" y2="1">
            <stop offset="0" stopColor="var(--series-1)" stopOpacity="0.22" />
            <stop offset="1" stopColor="var(--series-1)" stopOpacity="0" />
          </linearGradient>
        </defs>
        {[0, max / 2, max].map((t) => (
          <g key={t}>
            <line x1={PAD.left} x2={W - PAD.right} y1={y(t)} y2={y(t)} className="grid" />
            <text x={PAD.left - 8} y={y(t) + 4} textAnchor="end" className="axis">{money(t, currency, true)}</text>
          </g>
        ))}
        <path d={area} fill="url(#rev-fill)" />
        <path d={line} fill="none" stroke="var(--series-1)" strokeWidth={2} strokeLinejoin="round" />
        {todayIndex >= 0 && (
          <text x={x(todayIndex)} y={H - 8} textAnchor="middle" className="axis axis-strong">Today</text>
        )}
        <text x={x(0)} y={H - 8} textAnchor="start" className="axis">{formatDayKey(data[0].date, { month: 'short', day: 'numeric' })}</text>
        <text x={x(data.length - 1)} y={H - 8} textAnchor="end" className="axis">{formatDayKey(data[data.length - 1].date, { month: 'short', day: 'numeric' })}</text>
        {hover !== null && (
          <g>
            <line x1={x(hover)} x2={x(hover)} y1={PAD.top} y2={y(0)} className="crosshair" />
            <circle cx={x(hover)} cy={y(data[hover].revenue)} r={5} fill="var(--series-1)" stroke="var(--surface)" strokeWidth={2} />
          </g>
        )}
        <line x1={PAD.left} x2={W - PAD.right} y1={y(0)} y2={y(0)} className="baseline" />
      </svg>
      {h && (
        <div className="chart-tip" style={{ left: `${(x(hover!) / W) * 100}%` }}>
          <strong>{formatDayKey(h.date)}</strong>
          <span>{money(h.revenue, currency)}</span>
        </div>
      )}
    </div>
  );
}

/** Horizontal magnitude bars in one hue; the label carries identity. */
export function BarList({ rows, format }: { rows: { key: string; label: string; value: number; detail?: string }[]; format: (v: number) => string }) {
  const max = Math.max(1, ...rows.map((r) => r.value));
  return (
    <ul className="barlist">
      {rows.map((r) => (
        <li key={r.key} title={r.detail ? `${r.label}: ${r.detail}` : undefined}>
          <div className="barlist-row">
            <span>{r.label}</span>
            <strong>{format(r.value)}</strong>
          </div>
          <div className="barlist-track">
            <div className="barlist-fill" style={{ width: `${(r.value / max) * 100}%` }} />
          </div>
        </li>
      ))}
    </ul>
  );
}
