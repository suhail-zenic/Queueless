import { useDeferredValue, useState } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { ChevronLeft, ChevronRight, Inbox, Search } from 'lucide-react';
import { api, qs } from '../../api/client';
import type { Booking, BookingStatus, Paged } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { Button, Empty, ErrorNote, Input, PageHeader, Select, Spinner, StatusBadge } from '../../components/ui';
import { dateTime, money, statusLabel } from '../../lib/format';
import { BookingDetails, useBusiness, useStaff } from './shared';

type Range = 'upcoming' | 'past' | 'all';
const PAGE_SIZE = 15;

export function BookingsPage() {
  const { isOwner } = useAuth();
  const { data: business } = useBusiness();
  const { data: staff } = useStaff();
  const tz = business?.timeZoneId ?? 'UTC';
  const [range, setRange] = useState<Range>('upcoming');
  const [status, setStatus] = useState<BookingStatus | ''>('');
  const [staffId, setStaffId] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState<Booking | null>(null);
  const deferredSearch = useDeferredValue(search.trim());
  const [now] = useState(() => new Date().toISOString());

  const { data, isLoading, isFetching, error } = useQuery({
    queryKey: ['bookings', 'list', range, status, staffId, deferredSearch, page],
    queryFn: () =>
      api.get<Paged<Booking>>(
        `/api/bookings${qs({
          from: range === 'upcoming' ? now : undefined,
          to: range === 'past' ? now : undefined,
          ascending: range === 'upcoming',
          status,
          staffId,
          search: deferredSearch,
          page,
          pageSize: PAGE_SIZE,
        })}`,
      ),
    placeholderData: keepPreviousData,
  });

  const pages = data ? Math.max(1, Math.ceil(data.total / PAGE_SIZE)) : 1;
  const reset = <T,>(set: (v: T) => void) => (v: T) => {
    set(v);
    setPage(1);
  };

  return (
    <div className="page">
      <PageHeader title="Bookings" subtitle={data ? `${data.total} ${data.total === 1 ? 'booking' : 'bookings'}` : undefined} />

      <div className="filter-row">
        <div className="segmented">
          {(['upcoming', 'past', 'all'] as Range[]).map((r) => (
            <button key={r} className={range === r ? 'active' : ''} onClick={() => reset(setRange)(r)}>
              {r[0].toUpperCase() + r.slice(1)}
            </button>
          ))}
        </div>
        <div className="search">
          <Search size={16} />
          <Input placeholder="Search name, email or reference" value={search} onChange={(e) => reset(setSearch)(e.target.value)} />
        </div>
        <Select value={status} onChange={(e) => reset(setStatus)(e.target.value as BookingStatus | '')} aria-label="Status">
          <option value="">All statuses</option>
          {Object.entries(statusLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </Select>
        {isOwner && (
          <Select value={staffId} onChange={(e) => reset(setStaffId)(e.target.value)} aria-label="Team member">
            <option value="">Everyone</option>
            {staff?.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
          </Select>
        )}
      </div>

      <ErrorNote error={error} />
      <div className={`card table-card ${isFetching ? 'is-fetching' : ''}`}>
        {isLoading ? <Spinner /> : data && data.items.length === 0 ? (
          <Empty icon={<Inbox size={22} />} title="No bookings match">Try a different filter or date range.</Empty>
        ) : (
          <table className="table">
            <thead>
              <tr>
                <th>When</th>
                <th>Customer</th>
                <th>Service</th>
                <th>With</th>
                <th>Status</th>
                <th className="num">Price</th>
              </tr>
            </thead>
            <tbody>
              {data?.items.map((b) => (
                <tr key={b.id} onClick={() => setSelected(b)} tabIndex={0} onKeyDown={(e) => e.key === 'Enter' && setSelected(b)}>
                  <td>
                    <strong>{dateTime(b.startsAt, tz)}</strong>
                    <span className="muted small block">{b.reference}</span>
                  </td>
                  <td>
                    {b.customerName}
                    <span className="muted small block">{b.customerEmail}</span>
                  </td>
                  <td><span className="dot" style={{ background: b.serviceColor }} /> {b.serviceName}</td>
                  <td>{b.staffName}</td>
                  <td><StatusBadge status={b.status} /></td>
                  <td className="num">{money(b.price, b.currency)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {pages > 1 && (
        <div className="pager">
          <Button variant="secondary" icon={<ChevronLeft size={16} />} disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</Button>
          <span className="muted">Page {page} of {pages}</span>
          <Button variant="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>Next <ChevronRight size={16} /></Button>
        </div>
      )}

      {selected && <BookingDetails booking={selected} timeZone={tz} onClose={() => setSelected(null)} />}
    </div>
  );
}
