import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { ArrowDownRight, ArrowUpRight, CalendarClock, CalendarDays, Coffee, DollarSign, UserX, XCircle } from 'lucide-react';
import { api } from '../../api/client';
import type { Dashboard } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { BarList, BookingsChart, RevenueChart } from '../../components/charts';
import { Avatar, Empty, ErrorNote, PageHeader, Spinner, StatusBadge } from '../../components/ui';
import { dayKey, longDate, money, time } from '../../lib/format';

function Kpi({ label, value, icon, footer }: { label: string; value: string; icon: React.ReactNode; footer?: React.ReactNode }) {
  return (
    <div className="kpi card">
      <div className="kpi-top">
        <span className="muted">{label}</span>
        <span className="kpi-icon">{icon}</span>
      </div>
      <strong className="kpi-value">{value}</strong>
      {footer && <div className="kpi-footer small">{footer}</div>}
    </div>
  );
}

export function DashboardPage() {
  const { user } = useAuth();
  const { data, isLoading, error } = useQuery({ queryKey: ['dashboard'], queryFn: () => api.get<Dashboard>('/api/dashboard') });

  if (isLoading) return <Spinner />;
  if (error || !data) return <ErrorNote error={error} />;

  const tz = data.timeZoneId;
  const today = dayKey(new Date(), tz);
  const change = data.revenueLastMonth > 0 ? ((data.revenueThisMonth - data.revenueLastMonth) / data.revenueLastMonth) * 100 : null;
  const firstName = user?.fullName.split(' ')[0];

  return (
    <div className="page">
      <PageHeader
        title={`Good ${greeting()}, ${firstName}`}
        subtitle={`${longDate(new Date().toISOString(), tz)} · times shown in ${tz.replace('_', ' ')}`}
      />

      <div className="kpi-grid">
        <Kpi label="Appointments today" value={String(data.todayBookings)} icon={<CalendarDays size={18} />} footer={<span className="muted">{data.upcomingWeek} in the next 7 days</span>} />
        <Kpi
          label="Booked revenue this month"
          value={money(data.revenueThisMonth, data.currency)}
          icon={<DollarSign size={18} />}
          footer={
            change === null ? <span className="muted">No data for last month</span> : (
              <span className={change >= 0 ? 'trend-up' : 'trend-down'}>
                {change >= 0 ? <ArrowUpRight size={14} /> : <ArrowDownRight size={14} />}
                {Math.abs(change).toFixed(0)}% vs last month ({money(data.revenueLastMonth, data.currency)})
              </span>
            )
          }
        />
        <Kpi label="Cancellation rate" value={`${data.cancellationRate.toFixed(1)}%`} icon={<XCircle size={18} />} footer={<span className="muted">Last 30 days</span>} />
        <Kpi label="No-show rate" value={`${data.noShowRate.toFixed(1)}%`} icon={<UserX size={18} />} footer={<span className="muted">Of past appointments, 30 days</span>} />
      </div>

      <div className="dash-grid">
        <section className="card">
          <header className="card-header">
            <h2>Bookings per day</h2>
            <span className="muted small">Two weeks back, one week ahead</span>
          </header>
          <BookingsChart data={data.daily} today={today} />
        </section>
        <section className="card">
          <header className="card-header">
            <h2>Booked revenue</h2>
            <span className="muted small">Excludes cancellations</span>
          </header>
          <RevenueChart data={data.daily} currency={data.currency} today={today} />
        </section>
      </div>

      <div className="dash-grid dash-grid-3">
        <section className="card agenda">
          <header className="card-header">
            <h2>Today’s agenda</h2>
            <Link to="/app/calendar" className="link small">Open calendar</Link>
          </header>
          {data.todayAgenda.length === 0 ? (
            <Empty icon={<Coffee size={22} />} title="Nothing booked today">Enjoy the quiet, or share your booking page.</Empty>
          ) : (
            <ul className="agenda-list">
              {data.todayAgenda.map((b) => (
                <li key={b.id} className={b.status === 'Cancelled' ? 'is-cancelled' : ''}>
                  <span className="agenda-time">{time(b.startsAt, tz)}</span>
                  <span className="agenda-bar" style={{ background: b.serviceColor }} />
                  <div className="agenda-main">
                    <strong>{b.customerName}</strong>
                    <span className="muted small">{b.serviceName} · {b.staffName}</span>
                  </div>
                  <StatusBadge status={b.status} />
                </li>
              ))}
            </ul>
          )}
        </section>

        <section className="card">
          <header className="card-header">
            <h2>Top services</h2>
            <span className="muted small">Last 30 days</span>
          </header>
          <BarList
            rows={data.topServices.map((s) => ({ key: s.name, label: s.name, value: s.revenue, detail: `${s.bookings} bookings` }))}
            format={(v) => money(v, data.currency)}
          />
        </section>

        <section className="card">
          <header className="card-header">
            <h2>Team utilisation</h2>
            <span className="muted small">This week, Mon–Sun</span>
          </header>
          <ul className="util-list">
            {data.utilisation.map((u) => (
              <li key={u.staffId} title={`${Math.round(u.bookedMinutes / 60)} of ${Math.round(u.availableMinutes / 60)} working hours booked`}>
                <Avatar name={u.name} color={u.color} size={30} />
                <div className="util-main">
                  <div className="barlist-row">
                    <span>{u.name}</span>
                    <strong>{u.percent.toFixed(0)}%</strong>
                  </div>
                  <div className="barlist-track">
                    <div className="barlist-fill" style={{ width: `${Math.min(100, u.percent)}%` }} />
                  </div>
                </div>
              </li>
            ))}
          </ul>
          <p className="muted small util-note"><CalendarClock size={13} /> Booked time ÷ working hours</p>
        </section>
      </div>
    </div>
  );
}

function greeting() {
  const h = new Date().getHours();
  return h < 12 ? 'morning' : h < 18 ? 'afternoon' : 'evening';
}
