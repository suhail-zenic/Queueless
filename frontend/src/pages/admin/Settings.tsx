import { useEffect, useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Check, Copy, ExternalLink } from 'lucide-react';
import { api, ApiError } from '../../api/client';
import type { Settings } from '../../api/types';
import { Button, ErrorNote, Field, Input, PageHeader, Select, Spinner, Textarea } from '../../components/ui';
import { useBusiness } from './shared';

export function SettingsPage() {
  const { data, isLoading, error } = useBusiness();
  const queryClient = useQueryClient();
  const [form, setForm] = useState<Settings | null>(null);
  const [saved, setSaved] = useState(false);
  const [copied, setCopied] = useState(false);
  useEffect(() => setForm(data ?? null), [data]);

  const save = useMutation({
    mutationFn: (s: Settings) => api.put<Settings>('/api/settings', s),
    onSuccess: (s) => {
      queryClient.setQueryData(['settings'], s);
      void queryClient.invalidateQueries({ queryKey: ['dashboard'] });
      setSaved(true);
      window.setTimeout(() => setSaved(false), 2500);
    },
  });

  if (isLoading || !form) return error ? <ErrorNote error={error} /> : <Spinner />;
  const set = <K extends keyof Settings>(k: K, v: Settings[K]) => setForm({ ...form, [k]: v });
  const err = (f: string) => (save.error instanceof ApiError ? save.error.field(`settings.${f}`) ?? save.error.field(f) : undefined);
  const bookingUrl = `${window.location.origin}/book/${form.slug}`;

  return (
    <div className="page page-narrow">
      <PageHeader
        title="Settings"
        subtitle="Your public profile and booking rules."
        actions={<Button busy={save.isPending} icon={saved ? <Check size={16} /> : undefined} onClick={() => save.mutate(form)}>{saved ? 'Saved' : 'Save changes'}</Button>}
      />
      <ErrorNote error={save.error instanceof ApiError && Object.keys(save.error.fields).length ? null : save.error} />

      <section className="card form-section">
        <h2>Booking page</h2>
        <div className="share-link">
          <code>{bookingUrl}</code>
          <Button variant="secondary" icon={copied ? <Check size={16} /> : <Copy size={16} />} onClick={() => { void navigator.clipboard.writeText(bookingUrl); setCopied(true); window.setTimeout(() => setCopied(false), 2000); }}>
            {copied ? 'Copied' : 'Copy'}
          </Button>
          <a className="btn btn-ghost" href={bookingUrl} target="_blank" rel="noreferrer"><ExternalLink size={16} /> Open</a>
        </div>
        <div className="grid-2">
          <Field label="Business name" error={err('name')}><Input value={form.name} onChange={(e) => set('name', e.target.value)} /></Field>
          <Field label="Page address" error={err('slug')} hint="Lowercase letters, numbers and dashes.">
            <Input value={form.slug} onChange={(e) => set('slug', e.target.value.toLowerCase())} />
          </Field>
        </div>
        <Field label="Description"><Textarea value={form.description ?? ''} onChange={(e) => set('description', e.target.value)} /></Field>
        <div className="grid-2">
          <Field label="Phone"><Input value={form.phone ?? ''} onChange={(e) => set('phone', e.target.value)} /></Field>
          <Field label="Address"><Input value={form.address ?? ''} onChange={(e) => set('address', e.target.value)} /></Field>
        </div>
        <div className="grid-3">
          <Field label="Time zone" error={err('timeZoneId')}>
            <Select value={form.timeZoneId} onChange={(e) => set('timeZoneId', e.target.value)}>
              {Intl.supportedValuesOf('timeZone').map((tz) => <option key={tz}>{tz}</option>)}
            </Select>
          </Field>
          <Field label="Currency" error={err('currency')}><Input value={form.currency} maxLength={3} onChange={(e) => set('currency', e.target.value.toUpperCase())} /></Field>
          <Field label="Brand colour" error={err('brandColor')}>
            <div className="color-input">
              <input type="color" value={form.brandColor} onChange={(e) => set('brandColor', e.target.value)} />
              <Input value={form.brandColor} onChange={(e) => set('brandColor', e.target.value)} />
            </div>
          </Field>
        </div>
      </section>

      <section className="card form-section">
        <h2>Booking rules</h2>
        <div className="grid-2">
          <Field label="Start times every" error={err('slotIntervalMinutes')}>
            <Select value={form.slotIntervalMinutes} onChange={(e) => set('slotIntervalMinutes', Number(e.target.value))}>
              {[5, 10, 15, 20, 30, 60].map((m) => <option key={m} value={m}>{m} minutes</option>)}
            </Select>
          </Field>
          <Field label="Minimum notice" error={err('minNoticeMinutes')} hint="How soon before the start a customer can book.">
            <Select value={form.minNoticeMinutes} onChange={(e) => set('minNoticeMinutes', Number(e.target.value))}>
              {[0, 30, 60, 120, 240, 720, 1440].map((m) => <option key={m} value={m}>{m === 0 ? 'None' : m < 60 ? `${m} minutes` : `${m / 60} hours`}</option>)}
            </Select>
          </Field>
          <Field label="Book up to" error={err('maxAdvanceDays')}>
            <Select value={form.maxAdvanceDays} onChange={(e) => set('maxAdvanceDays', Number(e.target.value))}>
              {[7, 14, 30, 60, 90, 180].map((d) => <option key={d} value={d}>{d} days ahead</option>)}
            </Select>
          </Field>
          <Field label="Online cancellation" error={err('cancellationNoticeHours')} hint="Customers can cancel from their email link until this point.">
            <Select value={form.cancellationNoticeHours} onChange={(e) => set('cancellationNoticeHours', Number(e.target.value))}>
              {[0, 2, 6, 12, 24, 48].map((h) => <option key={h} value={h}>{h === 0 ? 'Any time before start' : `Up to ${h} hours before`}</option>)}
            </Select>
          </Field>
        </div>
      </section>
    </div>
  );
}
