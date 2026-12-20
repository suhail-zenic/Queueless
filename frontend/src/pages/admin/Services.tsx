import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Clock, CreditCard, Pencil, Plus, Scissors, Trash2 } from 'lucide-react';
import { api, ApiError } from '../../api/client';
import type { Service } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { Badge, Button, Empty, ErrorNote, Field, Input, Modal, PageHeader, Spinner, Textarea, Toggle } from '../../components/ui';
import { duration, money } from '../../lib/format';
import { useBusiness, useStaff } from './shared';

export const palette = ['#6366f1', '#3b82f6', '#06b6d4', '#10b981', '#f59e0b', '#f97316', '#ec4899', '#8b5cf6'];

type Draft = Omit<Service, 'id'> & { id?: string };
const blank: Draft = { name: '', description: '', durationMinutes: 30, bufferMinutes: 0, price: 0, color: palette[0], isActive: true, requiresPrepayment: false, staffIds: [] };

export function ServicesPage() {
  const { isOwner } = useAuth();
  const { data: business } = useBusiness();
  const { data: services, isLoading, error } = useQuery({ queryKey: ['services'], queryFn: () => api.get<Service[]>('/api/services') });
  const [editing, setEditing] = useState<Draft | null>(null);
  const currency = business?.currency ?? 'USD';

  return (
    <div className="page">
      <PageHeader
        title="Services"
        subtitle="What customers can book, how long it takes and what it costs."
        actions={isOwner && <Button icon={<Plus size={16} />} onClick={() => setEditing({ ...blank, staffIds: [] })}>New service</Button>}
      />
      <ErrorNote error={error} />
      {isLoading ? <Spinner /> : services?.length === 0 ? (
        <Empty icon={<Scissors size={22} />} title="No services yet">Add your first service to start taking bookings.</Empty>
      ) : (
        <div className="card-grid">
          {services?.map((s) => (
            <article key={s.id} className={`card service-card ${s.isActive ? '' : 'is-archived'}`}>
              <span className="service-stripe" style={{ background: s.color }} />
              <header>
                <h3>{s.name}</h3>
                {isOwner && (
                  <button className="icon-btn" onClick={() => setEditing(s)} aria-label={`Edit ${s.name}`}><Pencil size={16} /></button>
                )}
              </header>
              {s.description && <p className="muted small clamp-2">{s.description}</p>}
              <div className="service-meta">
                <span><Clock size={14} /> {duration(s.durationMinutes)}{s.bufferMinutes > 0 && <span className="muted"> + {s.bufferMinutes} min buffer</span>}</span>
                <strong>{money(s.price, currency)}</strong>
              </div>
              <div className="row wrap">
                {!s.isActive && <Badge>Archived</Badge>}
                {s.requiresPrepayment && <Badge tone="info"><CreditCard size={12} /> Prepaid</Badge>}
                <Badge>{s.staffIds.length} {s.staffIds.length === 1 ? 'person' : 'people'}</Badge>
              </div>
            </article>
          ))}
        </div>
      )}
      {editing && <ServiceEditor draft={editing} currency={currency} onClose={() => setEditing(null)} />}
    </div>
  );
}

function ServiceEditor({ draft, currency, onClose }: { draft: Draft; currency: string; onClose: () => void }) {
  const queryClient = useQueryClient();
  const { data: staff } = useStaff();
  const [form, setForm] = useState<Draft>(draft);
  const set = <K extends keyof Draft>(k: K, v: Draft[K]) => setForm({ ...form, [k]: v });
  const done = () => {
    void queryClient.invalidateQueries({ queryKey: ['services'] });
    void queryClient.invalidateQueries({ queryKey: ['staff'] });
    onClose();
  };

  const save = useMutation({
    mutationFn: () => (form.id ? api.put(`/api/services/${form.id}`, form) : api.post('/api/services', form)),
    onSuccess: done,
  });
  const remove = useMutation({ mutationFn: () => api.del(`/api/services/${form.id}`), onSuccess: done });
  const err = (f: string) => (save.error instanceof ApiError ? save.error.field(f) : undefined);

  return (
    <Modal
      title={form.id ? 'Edit service' : 'New service'}
      onClose={onClose}
      footer={
        <>
          {form.id && (
            <Button variant="ghost" className="mr-auto" icon={<Trash2 size={16} />} busy={remove.isPending} onClick={() => remove.mutate()}>
              Delete
            </Button>
          )}
          <Button variant="secondary" onClick={onClose}>Cancel</Button>
          <Button busy={save.isPending} onClick={() => save.mutate()}>Save service</Button>
        </>
      }
    >
      <div className="stack">
        <Field label="Name" error={err('name')}>
          <Input value={form.name} onChange={(e) => set('name', e.target.value)} autoFocus />
        </Field>
        <Field label="Description">
          <Textarea value={form.description ?? ''} onChange={(e) => set('description', e.target.value)} />
        </Field>
        <div className="grid-3">
          <Field label="Duration (min)" error={err('durationMinutes')}>
            <Input type="number" min={5} step={5} value={form.durationMinutes} onChange={(e) => set('durationMinutes', Number(e.target.value))} />
          </Field>
          <Field label="Buffer after (min)" error={err('bufferMinutes')}>
            <Input type="number" min={0} step={5} value={form.bufferMinutes} onChange={(e) => set('bufferMinutes', Number(e.target.value))} />
          </Field>
          <Field label={`Price (${currency})`} error={err('price')}>
            <Input type="number" min={0} step="0.01" value={form.price} onChange={(e) => set('price', Number(e.target.value))} />
          </Field>
        </div>
        <Field label="Colour">
          <div className="swatches">
            {palette.map((c) => (
              <button key={c} type="button" className={`swatch ${form.color === c ? 'selected' : ''}`} style={{ background: c }} onClick={() => set('color', c)} aria-label={c} />
            ))}
          </div>
        </Field>
        <Field label="Who performs it" error={err('staffIds')}>
          <div className="row wrap">
            {staff?.map((s) => {
              const on = form.staffIds.includes(s.id);
              return (
                <button key={s.id} type="button" className={`chip ${on ? 'chip-on' : ''}`} onClick={() => set('staffIds', on ? form.staffIds.filter((id) => id !== s.id) : [...form.staffIds, s.id])}>
                  <span className="chip-dot" style={{ background: s.color }} /> {s.name}
                </button>
              );
            })}
          </div>
        </Field>
        <Toggle checked={form.requiresPrepayment} onChange={(v) => set('requiresPrepayment', v)} label="Require payment when booking" />
        <Toggle checked={form.isActive} onChange={(v) => set('isActive', v)} label="Show on the booking page" />
        <ErrorNote error={save.error instanceof ApiError && Object.keys(save.error.fields).length ? null : save.error} />
        <ErrorNote error={remove.error} />
      </div>
    </Modal>
  );
}
