import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, CheckCircle2, Clock, CreditCard, Mail, Phone, StickyNote, User, UserX } from 'lucide-react';
import { api } from '../../api/client';
import type { Booking, BookingAction, Settings, Staff } from '../../api/types';
import { Button, ErrorNote, Field, Input, Modal, StatusBadge } from '../../components/ui';
import { longDate, money, time } from '../../lib/format';

/** Business time zone and currency: every admin screen formats times in the business's zone. */
export function useBusiness() {
  return useQuery({ queryKey: ['settings'], queryFn: () => api.get<Settings>('/api/settings'), staleTime: 5 * 60_000 });
}

export function useStaff() {
  return useQuery({ queryKey: ['staff'], queryFn: () => api.get<Staff[]>('/api/staff') });
}

export function BookingDetails({ booking, timeZone, onClose }: { booking: Booking; timeZone: string; onClose: () => void }) {
  const queryClient = useQueryClient();
  const [confirmCancel, setConfirmCancel] = useState(false);
  const [reason, setReason] = useState('');
  const started = new Date(booking.startsAt) <= new Date();
  const open = booking.status === 'Confirmed' || booking.status === 'PendingPayment';

  const update = useMutation({
    mutationFn: (action: BookingAction) => api.post<Booking>(`/api/bookings/${booking.id}/status`, { action, reason: reason || null }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['bookings'] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
      void queryClient.invalidateQueries({ queryKey: ['notifications'] });
      onClose();
    },
  });

  return (
    <Modal
      title={booking.reference}
      onClose={onClose}
      footer={
        open && (
          confirmCancel ? (
            <>
              <Button variant="ghost" onClick={() => setConfirmCancel(false)}>Keep booking</Button>
              <Button variant="danger" busy={update.isPending} onClick={() => update.mutate('Cancel')}>Cancel and notify customer</Button>
            </>
          ) : (
            <>
              <Button variant="ghost" icon={<Ban size={16} />} onClick={() => setConfirmCancel(true)}>Cancel</Button>
              {booking.status === 'Confirmed' && started && (
                <>
                  <Button variant="secondary" icon={<UserX size={16} />} busy={update.isPending} onClick={() => update.mutate('NoShow')}>No-show</Button>
                  <Button icon={<CheckCircle2 size={16} />} busy={update.isPending} onClick={() => update.mutate('Complete')}>Mark completed</Button>
                </>
              )}
            </>
          )
        )
      }
    >
      <div className="detail-head">
        <span className="detail-swatch" style={{ background: booking.serviceColor }} />
        <div>
          <h3>{booking.serviceName}</h3>
          <span className="muted">with {booking.staffName}</span>
        </div>
        <StatusBadge status={booking.status} />
      </div>
      <dl className="detail-list">
        <div><dt><Clock size={15} /> When</dt><dd>{longDate(booking.startsAt, timeZone)}, {time(booking.startsAt, timeZone)} – {time(booking.endsAt, timeZone)}</dd></div>
        <div><dt><User size={15} /> Customer</dt><dd>{booking.customerName}</dd></div>
        <div><dt><Mail size={15} /> Email</dt><dd><a className="link" href={`mailto:${booking.customerEmail}`}>{booking.customerEmail}</a></dd></div>
        {booking.customerPhone && <div><dt><Phone size={15} /> Phone</dt><dd>{booking.customerPhone}</dd></div>}
        <div>
          <dt><CreditCard size={15} /> Price</dt>
          <dd>
            {money(booking.price, booking.currency)}{' '}
            <span className="muted small">
              {booking.paymentStatus === 'Paid' ? '· paid online' : booking.paymentStatus === 'Pending' ? '· awaiting payment' : '· pay at visit'}
            </span>
          </dd>
        </div>
        {booking.notes && <div><dt><StickyNote size={15} /> Notes</dt><dd>{booking.notes}</dd></div>}
        {booking.cancellationReason && <div><dt><Ban size={15} /> Reason</dt><dd>{booking.cancellationReason}</dd></div>}
      </dl>
      {confirmCancel && (
        <Field label="Reason (shared with the customer)">
          <Input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="e.g. Stylist is unwell" autoFocus />
        </Field>
      )}
      <ErrorNote error={update.error} />
    </Modal>
  );
}
