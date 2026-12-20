import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { KeyRound, Pencil, Plus, Trash2, UserPlus } from 'lucide-react';
import { api, ApiError } from '../../api/client';
import type { Hours, Service, Staff } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { Avatar, Badge, Button, Empty, ErrorNote, Field, Input, Modal, PageHeader, Spinner, Toggle } from '../../components/ui';
import { weekdays } from '../../lib/format';
import { palette } from './Services';
import { useStaff } from './shared';

type Draft = Omit<Staff, 'id' | 'hasLogin'> & { id?: string; hasLogin?: boolean; loginPassword: string };
const weekOrder = [1, 2, 3, 4, 5, 6, 0];

export function StaffPage() {
  const { isOwner } = useAuth();
  const { data: staff, isLoading, error } = useStaff();
  const [editing, setEditing] = useState<Draft | null>(null);

  const blank: Draft = {
    name: '', title: '', email: '', color: palette[(staff?.length ?? 0) % palette.length], isActive: true, serviceIds: [], loginPassword: '',
    hours: [1, 2, 3, 4, 5].map((day) => ({ day, start: '09:00', end: '17:00' })),
  };

  return (
    <div className="page">
      <PageHeader
        title="Team"
        subtitle="Working hours drive availability on your booking page."
        actions={isOwner && <Button icon={<UserPlus size={16} />} onClick={() => setEditing(blank)}>Add team member</Button>}
      />
      <ErrorNote error={error} />
      {isLoading ? <Spinner /> : staff?.length === 0 ? (
        <Empty icon={<UserPlus size={22} />} title="No team members">Add the people customers can book with.</Empty>
      ) : (
        <div className="card-grid">
          {staff?.map((s) => (
            <article key={s.id} className={`card staff-card ${s.isActive ? '' : 'is-archived'}`}>
              <header>
                <Avatar name={s.name} color={s.color} size={44} />
                <div>
                  <h3>{s.name}</h3>
                  <span className="muted small">{s.title || 'Team member'}</span>
                </div>
                {isOwner && <button className="icon-btn" onClick={() => setEditing({ ...s, loginPassword: '' })} aria-label={`Edit ${s.name}`}><Pencil size={16} /></button>}
              </header>
              <div className="week-strip">
                {weekOrder.map((d) => {
                  const h = s.hours.filter((x) => x.day === d);
                  return (
                    <div key={d} className={h.length ? 'on' : ''} title={h.length ? h.map((x) => `${x.start}–${x.end}`).join(', ') : 'Day off'}>
                      <span>{weekdays[d][0]}</span>
                      <small>{h.length ? `${h[0].start.replace(':00', '')}–${h[h.length - 1].end.replace(':00', '')}` : 'off'}</small>
                    </div>
                  );
                })}
              </div>
              <div className="row wrap">
                {!s.isActive && <Badge>Inactive</Badge>}
                {s.hasLogin && <Badge tone="info"><KeyRound size={12} /> Can sign in</Badge>}
                <Badge>{s.serviceIds.length} services</Badge>
              </div>
            </article>
          ))}
        </div>
      )}
      {editing && <StaffEditor draft={editing} onClose={() => setEditing(null)} />}
    </div>
  );
}

function StaffEditor({ draft, onClose }: { draft: Draft; onClose: () => void }) {
  const queryClient = useQueryClient();
  const { data: services } = useQuery({ queryKey: ['services'], queryFn: () => api.get<Service[]>('/api/services') });
  const [form, setForm] = useState<Draft>(draft);
  const set = <K extends keyof Draft>(k: K, v: Draft[K]) => setForm({ ...form, [k]: v });

  const save = useMutation({
    mutationFn: () => {
      const body = { ...form, loginPassword: form.loginPassword || null, email: form.email || null };
      return form.id ? api.put(`/api/staff/${form.id}`, body) : api.post('/api/staff', body);
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['staff'] });
      void queryClient.invalidateQueries({ queryKey: ['services'] });
      onClose();
    },
  });
  const err = (f: string) => (save.error instanceof ApiError ? save.error.field(f) : undefined);

  const setDay = (day: number, hours: Hours[]) => set('hours', [...form.hours.filter((h) => h.day !== day), ...hours]);

  return (
    <Modal
      wide
      title={form.id ? `Edit ${draft.name}` : 'Add team member'}
      onClose={onClose}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>Cancel</Button>
          <Button busy={save.isPending} onClick={() => save.mutate()}>Save</Button>
        </>
      }
    >
      <div className="editor-split">
        <div className="stack">
          <Field label="Name" error={err('name')}><Input value={form.name} onChange={(e) => set('name', e.target.value)} autoFocus /></Field>
          <Field label="Title"><Input value={form.title ?? ''} onChange={(e) => set('title', e.target.value)} placeholder="Senior Stylist" /></Field>
          <Field label="Email" error={err('email')} hint="Needed to give them a login.">
            <Input type="email" value={form.email ?? ''} onChange={(e) => set('email', e.target.value)} />
          </Field>
          {!form.hasLogin && (
            <Field label="Login password (optional)" error={err('loginPassword')} hint="Set one to let them sign in and see their own schedule.">
              <Input type="password" value={form.loginPassword} onChange={(e) => set('loginPassword', e.target.value)} autoComplete="new-password" />
            </Field>
          )}
          <Field label="Colour">
            <div className="swatches">
              {palette.map((c) => (
                <button key={c} type="button" className={`swatch ${form.color === c ? 'selected' : ''}`} style={{ background: c }} onClick={() => set('color', c)} aria-label={c} />
              ))}
            </div>
          </Field>
          <Field label="Services">
            <div className="row wrap">
              {services?.map((s) => {
                const on = form.serviceIds.includes(s.id);
                return (
                  <button key={s.id} type="button" className={`chip ${on ? 'chip-on' : ''}`} onClick={() => set('serviceIds', on ? form.serviceIds.filter((id) => id !== s.id) : [...form.serviceIds, s.id])}>
                    <span className="chip-dot" style={{ background: s.color }} /> {s.name}
                  </button>
                );
              })}
            </div>
          </Field>
          <Toggle checked={form.isActive} onChange={(v) => set('isActive', v)} label="Accepting bookings" />
        </div>

        <div>
          <span className="field-label">Working hours</span>
          <div className="hours-editor">
            {weekOrder.map((day) => {
              const shifts = form.hours.filter((h) => h.day === day).sort((a, b) => a.start.localeCompare(b.start));
              return (
                <div key={day} className="hours-row">
                  <Toggle checked={shifts.length > 0} onChange={(on) => setDay(day, on ? [{ day, start: '09:00', end: '17:00' }] : [])} label={weekdays[day].slice(0, 3)} />
                  <div className="shifts">
                    {shifts.length === 0 && <span className="muted small">Day off</span>}
                    {shifts.map((s, i) => (
                      <div key={i} className="shift">
                        <Input type="time" value={s.start} onChange={(e) => setDay(day, shifts.map((x, j) => (j === i ? { ...x, start: e.target.value } : x)))} />
                        <span className="muted">–</span>
                        <Input type="time" value={s.end} onChange={(e) => setDay(day, shifts.map((x, j) => (j === i ? { ...x, end: e.target.value } : x)))} />
                        {i > 0 ? (
                          <button className="icon-btn" onClick={() => setDay(day, shifts.filter((_, j) => j !== i))} aria-label="Remove shift"><Trash2 size={15} /></button>
                        ) : (
                          <button className="icon-btn" onClick={() => setDay(day, [...shifts, { day, start: '18:00', end: '20:00' }])} aria-label="Add split shift" title="Add a split shift"><Plus size={15} /></button>
                        )}
                      </div>
                    ))}
                  </div>
                </div>
              );
            })}
          </div>
          {err('hours') && <span className="field-error">{err('hours')}</span>}
        </div>
      </div>
      <ErrorNote error={save.error instanceof ApiError && Object.keys(save.error.fields).length ? null : save.error} />
    </Modal>
  );
}
