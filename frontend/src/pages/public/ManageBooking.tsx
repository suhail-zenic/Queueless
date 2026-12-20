import { useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarCheck2, CalendarX2, Clock, CreditCard, Lock, MapPin, PartyPopper, User } from 'lucide-react';
import { api } from '../../api/client';
import type { ManagedBooking } from '../../api/types';
import { Button, Empty, ErrorNote, Field, Input, Spinner, StatusBadge } from '../../components/ui';
import { longDate, money, time } from '../../lib/format';

export function ManageBooking() {
  const { reference = '' } = useParams();
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const payment = params.get('payment');
  const isNew = params.get('new') === '1';
  const queryClient = useQueryClient();
  const key = ['managed', reference, token];

  const { data: b, isLoading, error } = useQuery({
    queryKey: key,
    queryFn: () => api.get<ManagedBooking>(`/api/public/bookings/${reference}?token=${encodeURIComponent(token)}`),
    // Back from Stripe: the webhook may land a moment after the redirect, so poll briefly.
    refetchInterval: (q) => (payment === 'success' && q.state.data?.status === 'PendingPayment' ? 2000 : false),
  });

  const [cancelling, setCancelling] = useState(false);
  const [reason, setReason] = useState('');
  const refresh = () => queryClient.invalidateQueries({ queryKey: key });
  const cancel = useMutation({ mutationFn: () => api.post(`/api/public/bookings/${reference}/cancel`, { token, reason: reason || null }), onSuccess: refresh });
  const pay = useMutation({ mutationFn: () => api.post(`/api/public/bookings/${reference}/simulate-payment`, { token }), onSuccess: refresh });

  if (isLoading) return <div className="center-screen"><Spinner /></div>;
  if (error || !b) {
    return (
      <div className="center-screen">
        <Empty icon={<Lock size={24} />} title="We couldn’t find that booking">The link may be incomplete. Use the link from your confirmation email.</Empty>
      </div>
    );
  }

  const tz = b.timeZoneId;
  const justPaid = b.paymentStatus === 'Paid' && (payment === 'success' || pay.isSuccess);

  return (
    <div className="manage-page">
      <div className="manage-card card">
        {b.status === 'Confirmed' && (isNew || justPaid) && (
          <div className="success-hero">
            <div className="success-icon"><PartyPopper size={26} /></div>
            <h1>You’re booked!</h1>
            <p className="muted">A confirmation is on its way to your inbox.</p>
          </div>
        )}
        {b.status === 'PendingPayment' && (
          <div className="success-hero pending">
            <div className="success-icon"><CreditCard size={26} /></div>
            <h1>{payment === 'success' ? 'Confirming your payment…' : 'Complete payment to confirm'}</h1>
            <p className="muted">Your time is held for a few minutes while you pay.</p>
          </div>
        )}

        <header className="manage-head">
          <div>
            <span className="muted small">{b.businessName}</span>
            <h2>{b.serviceName}</h2>
          </div>
          <StatusBadge status={b.status} />
        </header>

        <dl className="detail-list">
          <div><dt><CalendarCheck2 size={15} /> Date</dt><dd>{longDate(b.startsAt, tz)}</dd></div>
          <div><dt><Clock size={15} /> Time</dt><dd>{time(b.startsAt, tz)} – {time(b.endsAt, tz)} <span className="muted small">({tz.replace('_', ' ')})</span></dd></div>
          <div><dt><User size={15} /> With</dt><dd>{b.staffName}</dd></div>
          {b.businessAddress && <div><dt><MapPin size={15} /> Where</dt><dd>{b.businessAddress}</dd></div>}
          <div>
            <dt><CreditCard size={15} /> Price</dt>
            <dd>{money(b.price, b.currency)} <span className="muted small">{b.paymentStatus === 'Paid' ? '· paid' : b.paymentStatus === 'Pending' ? '· due now' : '· pay at your visit'}</span></dd>
          </div>
          <div><dt>Reference</dt><dd><code>{b.reference}</code></dd></div>
        </dl>

        {b.status === 'PendingPayment' && b.paymentSimulated && payment !== 'success' && (
          <div className="test-checkout">
            <div className="test-checkout-head">
              <strong>Test checkout</strong>
              <span className="badge badge-warning">Demo mode, no real charge</span>
            </div>
            <p className="muted small">Stripe isn’t configured on this server, so payments are simulated. With a Stripe key, customers are sent to Stripe Checkout instead.</p>
            <div className="fake-card"><CreditCard size={16} /> 4242 4242 4242 4242 <span className="muted">12/34 · 123</span></div>
            <ErrorNote error={pay.error} />
            <Button className="btn-block btn-lg" busy={pay.isPending} onClick={() => pay.mutate()}>Pay {money(b.price, b.currency)}</Button>
          </div>
        )}

        {b.status === 'Cancelled' && <div className="info-note"><CalendarX2 size={16} /> This booking was cancelled.</div>}
        {b.status === 'Expired' && <div className="info-note"><CalendarX2 size={16} /> Payment wasn’t completed in time, so the slot was released.</div>}

        {(b.status === 'Confirmed' || b.status === 'PendingPayment') && (
          <div className="manage-actions">
            {!b.canCancel ? (
              <p className="muted small">Online cancellation closed {b.cancellationNoticeHours} hours before the appointment. Please contact {b.businessName}.</p>
            ) : cancelling ? (
              <div className="stack">
                <Field label="Reason (optional)"><Input value={reason} onChange={(e) => setReason(e.target.value)} autoFocus /></Field>
                <div className="row">
                  <Button variant="ghost" onClick={() => setCancelling(false)}>Keep my booking</Button>
                  <Button variant="danger" busy={cancel.isPending} onClick={() => cancel.mutate()}>Cancel booking</Button>
                </div>
                <ErrorNote error={cancel.error} />
              </div>
            ) : (
              <Button variant="secondary" onClick={() => setCancelling(true)}>Cancel booking</Button>
            )}
          </div>
        )}

        <Link to={`/book/${b.businessSlug}`} className="link small center block">Book another appointment</Link>
      </div>
    </div>
  );
}
