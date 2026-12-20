import { useMemo, useState, type CSSProperties, type FormEvent } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, CalendarX2, Check, ChevronLeft, ChevronRight, Clock, CreditCard, MapPin, Phone, Shuffle } from 'lucide-react';
import { api, ApiError, qs } from '../../api/client';
import type { Availability, BookingCreated, PublicBusiness } from '../../api/types';
import { Avatar, Button, Empty, ErrorNote, Field, Input, Spinner, Textarea } from '../../components/ui';
import { addDays, dayKey, duration, formatDayKey, longDate, money, time } from '../../lib/format';

type Step = 0 | 1 | 2 | 3;
const steps = ['Service', 'Professional', 'Time', 'Details'];
const DAYS_VISIBLE = 7;

export function BookingWizard() {
  const { slug = '' } = useParams();
  const { data: business, isLoading, error } = useQuery({
    queryKey: ['public', slug],
    queryFn: () => api.get<PublicBusiness>(`/api/public/businesses/${slug}`),
  });

  if (isLoading) return <div className="center-screen"><Spinner /></div>;
  if (error || !business) {
    return (
      <div className="center-screen">
        <Empty icon={<CalendarX2 size={24} />} title="Booking page not found">Check the link, or ask the business for their booking page.</Empty>
      </div>
    );
  }
  return <Wizard business={business} />;
}

function Wizard({ business }: { business: PublicBusiness }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const tz = business.timeZoneId;
  const today = dayKey(new Date(), tz);
  const [step, setStep] = useState<Step>(0);
  const [serviceId, setServiceId] = useState<string | null>(null);
  const [staffId, setStaffId] = useState<string | null>(null);
  const [windowStart, setWindowStart] = useState(today);
  const [date, setDate] = useState(today);
  const [slot, setSlot] = useState<string | null>(null);
  const [details, setDetails] = useState({ customerName: '', customerEmail: '', customerPhone: '', notes: '' });

  const service = business.services.find((s) => s.id === serviceId);
  const staff = business.staff.find((s) => s.id === staffId);
  const eligibleStaff = business.staff.filter((s) => service?.staffIds.includes(s.id));
  const lastDay = addDays(today, business.maxAdvanceDays);
  const days = Array.from({ length: DAYS_VISIBLE }, (_, i) => addDays(windowStart, i)).filter((d) => d <= lastDay);

  const availability = useQuery({
    queryKey: ['availability', business.slug, serviceId, staffId, date],
    queryFn: () => api.get<Availability>(`/api/public/businesses/${business.slug}/availability${qs({ serviceId, staffId, date })}`),
    enabled: step >= 2 && !!serviceId,
  });

  const book = useMutation({
    mutationFn: () =>
      api.post<BookingCreated>(`/api/public/businesses/${business.slug}/bookings`, {
        serviceId,
        staffId,
        startsAt: slot,
        ...details,
        customerPhone: details.customerPhone || null,
        notes: details.notes || null,
      }),
    onSuccess: (r) => {
      if (r.checkoutUrl) window.location.href = r.checkoutUrl;
      else navigate(`/booking/${r.reference}?token=${encodeURIComponent(r.manageToken)}&new=1`);
    },
    onError: (e) => {
      // The slot was taken a moment ago: refresh times and send the customer back to choose again.
      if (e instanceof ApiError && e.status === 409) {
        void queryClient.invalidateQueries({ queryKey: ['availability'] });
        setSlot(null);
        setStep(2);
      }
    },
  });

  const grouped = useMemo(() => {
    const slots = availability.data?.slots ?? [];
    const part = (t: string) => (Number(t.slice(0, 2)) < 12 ? 'Morning' : Number(t.slice(0, 2)) < 17 ? 'Afternoon' : 'Evening');
    return ['Morning', 'Afternoon', 'Evening']
      .map((p) => ({ label: p, slots: slots.filter((s) => part(s.localTime) === p) }))
      .filter((g) => g.slots.length > 0);
  }, [availability.data]);

  const fieldError = (f: string) => (book.error instanceof ApiError ? book.error.field(f) : undefined);
  const go = (s: Step) => {
    book.reset();
    setStep(s);
  };

  return (
    <div className="booking-page" style={{ '--brand': business.brandColor } as CSSProperties}>
      <header className="booking-hero">
        <div className="booking-hero-inner">
          <Avatar name={business.name} color={business.brandColor} size={56} />
          <div>
            <h1>{business.name}</h1>
            {business.description && <p>{business.description}</p>}
            <div className="row wrap muted small">
              {business.address && <span><MapPin size={14} /> {business.address}</span>}
              {business.phone && <span><Phone size={14} /> {business.phone}</span>}
            </div>
          </div>
        </div>
      </header>

      <div className="booking-layout">
        <main className="booking-main card">
          <ol className="stepper">
            {steps.map((label, i) => (
              <li key={label} className={i === step ? 'current' : i < step ? 'done' : ''}>
                <span>{i < step ? <Check size={14} /> : i + 1}</span> {label}
              </li>
            ))}
          </ol>

          {step > 0 && (
            <button className="back-link" onClick={() => go((step - 1) as Step)}>
              <ArrowLeft size={16} /> Back
            </button>
          )}

          {step === 0 && (
            <div className="option-list">
              <h2>Choose a service</h2>
              {business.services.map((s) => (
                <button
                  key={s.id}
                  className={`option ${serviceId === s.id ? 'selected' : ''}`}
                  onClick={() => {
                    setServiceId(s.id);
                    setStaffId(null);
                    setSlot(null);
                    go(1);
                  }}
                >
                  <div>
                    <strong>{s.name}</strong>
                    {s.description && <span className="muted small">{s.description}</span>}
                    <span className="option-meta"><Clock size={13} /> {duration(s.durationMinutes)}{s.requiresPrepayment && <><CreditCard size={13} /> Pay online to reserve</>}</span>
                  </div>
                  <strong className="price">{money(s.price, business.currency)}</strong>
                </button>
              ))}
            </div>
          )}

          {step === 1 && service && (
            <div className="option-list">
              <h2>Who would you like?</h2>
              <button className="option" onClick={() => { setStaffId(null); setSlot(null); go(2); }}>
                <div className="row">
                  <span className="avatar any"><Shuffle size={16} /></span>
                  <div><strong>No preference</strong><span className="muted small">See the most times, with whoever is free</span></div>
                </div>
              </button>
              {eligibleStaff.map((s) => (
                <button key={s.id} className={`option ${staffId === s.id ? 'selected' : ''}`} onClick={() => { setStaffId(s.id); setSlot(null); go(2); }}>
                  <div className="row">
                    <Avatar name={s.name} color={s.color} size={40} />
                    <div><strong>{s.name}</strong><span className="muted small">{s.title}</span></div>
                  </div>
                </button>
              ))}
            </div>
          )}

          {step === 2 && service && (
            <div>
              <h2>Pick a time</h2>
              <div className="date-strip">
                <button className="icon-btn" disabled={windowStart <= today} onClick={() => setWindowStart(addDays(windowStart, -DAYS_VISIBLE))} aria-label="Earlier dates"><ChevronLeft size={18} /></button>
                {days.map((d) => (
                  <button key={d} className={`date-pill ${date === d ? 'selected' : ''}`} onClick={() => { setDate(d); setSlot(null); }}>
                    <span>{d === today ? 'Today' : formatDayKey(d, { weekday: 'short' })}</span>
                    <strong>{formatDayKey(d, { day: 'numeric' })}</strong>
                    <span>{formatDayKey(d, { month: 'short' })}</span>
                  </button>
                ))}
                <button className="icon-btn" disabled={addDays(windowStart, DAYS_VISIBLE) > lastDay} onClick={() => { const next = addDays(windowStart, DAYS_VISIBLE); setWindowStart(next); setDate(next); setSlot(null); }} aria-label="Later dates"><ChevronRight size={18} /></button>
              </div>

              {book.error instanceof ApiError && book.error.status === 409 && <ErrorNote error={book.error} />}
              {availability.isLoading ? <Spinner label="Finding open times…" /> : grouped.length === 0 ? (
                <Empty icon={<CalendarX2 size={22} />} title="Fully booked">
                  No times on {formatDayKey(date, { weekday: 'long', month: 'long', day: 'numeric' })}. Try another day{staffId ? ' or “No preference”' : ''}.
                </Empty>
              ) : (
                grouped.map((g) => (
                  <div key={g.label} className="slot-group">
                    <span className="muted small">{g.label}</span>
                    <div className="slot-grid">
                      {g.slots.map((s) => (
                        <button key={s.startsAt} className={`slot ${slot === s.startsAt ? 'selected' : ''}`} onClick={() => { setSlot(s.startsAt); go(3); }}>
                          {time(s.startsAt, tz)}
                        </button>
                      ))}
                    </div>
                  </div>
                ))
              )}
              <p className="muted small tz-note">Times are in {tz.replace('_', ' ')}.</p>
            </div>
          )}

          {step === 3 && service && slot && (
            <form
              className="stack"
              onSubmit={(e: FormEvent) => {
                e.preventDefault();
                book.mutate();
              }}
            >
              <h2>Your details</h2>
              <Field label="Full name" error={fieldError('customerName')}>
                <Input value={details.customerName} onChange={(e) => setDetails({ ...details, customerName: e.target.value })} autoComplete="name" required autoFocus />
              </Field>
              <div className="grid-2">
                <Field label="Email" error={fieldError('customerEmail')} hint="We’ll send your confirmation here.">
                  <Input type="email" value={details.customerEmail} onChange={(e) => setDetails({ ...details, customerEmail: e.target.value })} autoComplete="email" required />
                </Field>
                <Field label="Phone (optional)" error={fieldError('customerPhone')}>
                  <Input type="tel" value={details.customerPhone} onChange={(e) => setDetails({ ...details, customerPhone: e.target.value })} autoComplete="tel" />
                </Field>
              </div>
              <Field label="Anything we should know? (optional)" error={fieldError('notes')}>
                <Textarea value={details.notes} onChange={(e) => setDetails({ ...details, notes: e.target.value })} />
              </Field>
              {book.error instanceof ApiError && Object.keys(book.error.fields).length === 0 && <ErrorNote error={book.error} />}
              <Button type="submit" busy={book.isPending} className="btn-block btn-lg btn-brand">
                {service.requiresPrepayment ? `Continue to payment · ${money(service.price, business.currency)}` : 'Confirm booking'}
              </Button>
              <p className="muted small center">
                {business.cancellationNoticeHours > 0
                  ? `Free cancellation up to ${business.cancellationNoticeHours} hours before your appointment.`
                  : 'Free cancellation any time before your appointment.'}
              </p>
            </form>
          )}
        </main>

        <aside className="booking-summary card">
          <h3>Your appointment</h3>
          {!service ? <p className="muted small">Choose a service to get started.</p> : (
            <dl>
              <div><dt>Service</dt><dd>{service.name}</dd></div>
              <div><dt>Duration</dt><dd>{duration(service.durationMinutes)}</dd></div>
              {step >= 2 && <div><dt>With</dt><dd>{staff?.name ?? 'First available'}</dd></div>}
              {slot && <div><dt>When</dt><dd>{longDate(slot, tz)}<br />{time(slot, tz)}</dd></div>}
              <div className="total"><dt>Total</dt><dd>{money(service.price, business.currency)}</dd></div>
            </dl>
          )}
          {service?.requiresPrepayment && <p className="muted small"><CreditCard size={13} /> Paid online to secure your time.</p>}
        </aside>
      </div>
      <footer className="booking-footer muted small">Powered by <a href="/" className="link">QueueLess</a></footer>
    </div>
  );
}
