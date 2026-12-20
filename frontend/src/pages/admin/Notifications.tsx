import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { AlertTriangle, CheckCircle2, Clock3, MailOpen, MinusCircle } from 'lucide-react';
import { api } from '../../api/client';
import type { Notification } from '../../api/types';
import { Empty, ErrorNote, Modal, PageHeader, Spinner } from '../../components/ui';
import { dateTime } from '../../lib/format';
import { useBusiness } from './shared';

const typeLabel: Record<Notification['type'], string> = {
  BookingConfirmed: 'Confirmation',
  BookingReminder: 'Reminder',
  BookingCancelled: 'Cancellation',
  PaymentRequested: 'Payment request',
};

const statusIcon = {
  Sent: <CheckCircle2 size={15} className="tone-good" />,
  Pending: <Clock3 size={15} className="tone-info" />,
  Skipped: <MinusCircle size={15} className="tone-muted" />,
  Failed: <AlertTriangle size={15} className="tone-critical" />,
};

export function NotificationsPage() {
  const { data: business } = useBusiness();
  const tz = business?.timeZoneId ?? 'UTC';
  const [open, setOpen] = useState<Notification | null>(null);
  const { data, isLoading, error } = useQuery({
    queryKey: ['notifications'],
    queryFn: () => api.get<Notification[]>('/api/notifications'),
    refetchInterval: 10_000,
  });

  return (
    <div className="page">
      <PageHeader
        title="Emails"
        subtitle="Every customer email goes through a transactional outbox and is retried with backoff until delivered."
      />
      <ErrorNote error={error} />
      <div className="card table-card">
        {isLoading ? <Spinner /> : data?.length === 0 ? (
          <Empty icon={<MailOpen size={22} />} title="No emails yet">Confirmations and reminders will appear here as customers book.</Empty>
        ) : (
          <table className="table">
            <thead>
              <tr><th>Status</th><th>Type</th><th>Recipient</th><th>Subject</th><th>Scheduled</th></tr>
            </thead>
            <tbody>
              {data?.map((n) => (
                <tr key={n.id} onClick={() => setOpen(n)} tabIndex={0} onKeyDown={(e) => e.key === 'Enter' && setOpen(n)}>
                  <td><span className="status-cell">{statusIcon[n.status]} {n.status}{n.attempts > 1 && <span className="muted small"> · {n.attempts} tries</span>}</span></td>
                  <td>{typeLabel[n.type]}</td>
                  <td>{n.recipient}</td>
                  <td className="truncate">{n.subject}</td>
                  <td className="muted">{dateTime(n.availableAt, tz)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      {open && (
        <Modal title={open.subject} onClose={() => setOpen(null)}>
          <p className="muted small">To {open.recipient} · {typeLabel[open.type]} · {open.status}</p>
          {open.lastError && <div className="error-note"><AlertTriangle size={16} /> {open.lastError}</div>}
          <pre className="email-body">{open.body}</pre>
        </Modal>
      )}
    </div>
  );
}
