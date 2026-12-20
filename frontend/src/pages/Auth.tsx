import { useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Sparkles } from 'lucide-react';
import { api, ApiError } from '../api/client';
import type { Meta } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { Logo } from '../components/Logo';
import { Button, ErrorNote, Field, Input, Select } from '../components/ui';

function AuthCard({ title, subtitle, children }: { title: string; subtitle: string; children: React.ReactNode }) {
  return (
    <div className="auth-page">
      <div className="auth-card">
        <Logo />
        <h1>{title}</h1>
        <p className="muted">{subtitle}</p>
        {children}
      </div>
    </div>
  );
}

export function Login() {
  const { login } = useAuth();
  const navigate = useNavigate();
  const from = (useLocation().state as { from?: string } | null)?.from ?? '/app';
  const { data: meta } = useQuery({ queryKey: ['meta'], queryFn: () => api.get<Meta>('/api/meta') });
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  async function signIn(e: string, p: string) {
    setBusy(true);
    setError(null);
    try {
      await login(e, p);
      navigate(from, { replace: true });
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthCard title="Welcome back" subtitle="Sign in to manage your bookings.">
      <form
        className="stack"
        onSubmit={(e: FormEvent) => {
          e.preventDefault();
          void signIn(email, password);
        }}
      >
        <Field label="Email">
          <Input type="email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} required />
        </Field>
        <Field label="Password">
          <Input type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
        </Field>
        <ErrorNote error={error} />
        <Button type="submit" busy={busy} className="btn-block">Sign in</Button>
      </form>

      {meta?.demo && (
        <div className="demo-logins">
          <span className="muted small"><Sparkles size={14} /> Explore with demo data</span>
          <div className="row">
            <Button variant="secondary" disabled={busy} onClick={() => void signIn(meta.demo!.ownerEmail, meta.demo!.password)}>
              Demo owner
            </Button>
            <Button variant="secondary" disabled={busy} onClick={() => void signIn(meta.demo!.staffEmail, meta.demo!.password)}>
              Demo staff
            </Button>
          </div>
        </div>
      )}

      <p className="muted small center">
        New to QueueLess? <Link to="/register" className="link">Create your business</Link>
      </p>
    </AuthCard>
  );
}

const currencies = ['USD', 'EUR', 'GBP', 'CAD', 'AUD', 'INR', 'AED', 'PKR', 'SGD'];

export function Register() {
  const { register } = useAuth();
  const navigate = useNavigate();
  const [form, setForm] = useState({
    businessName: '',
    ownerName: '',
    email: '',
    password: '',
    timeZoneId: Intl.DateTimeFormat().resolvedOptions().timeZone,
    currency: 'USD',
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const fieldError = (name: string) => (error instanceof ApiError ? error.field(name) : undefined);
  const set = (k: keyof typeof form) => (e: { target: { value: string } }) => setForm({ ...form, [k]: e.target.value });

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await register(form);
      navigate('/app', { replace: true });
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthCard title="Create your business" subtitle="Your booking page is ready in under a minute.">
      <form className="stack" onSubmit={submit}>
        <Field label="Business name" error={fieldError('businessName')}>
          <Input value={form.businessName} onChange={set('businessName')} placeholder="Glow Studio" required />
        </Field>
        <Field label="Your name" error={fieldError('ownerName')}>
          <Input value={form.ownerName} onChange={set('ownerName')} autoComplete="name" required />
        </Field>
        <Field label="Email" error={fieldError('email')}>
          <Input type="email" value={form.email} onChange={set('email')} autoComplete="email" required />
        </Field>
        <Field label="Password" error={fieldError('password')} hint="At least 8 characters, with a letter and a number.">
          <Input type="password" value={form.password} onChange={set('password')} autoComplete="new-password" required />
        </Field>
        <div className="grid-2">
          <Field label="Time zone" error={fieldError('timeZoneId')}>
            <Select value={form.timeZoneId} onChange={set('timeZoneId')}>
              {Intl.supportedValuesOf('timeZone').map((tz) => <option key={tz}>{tz}</option>)}
            </Select>
          </Field>
          <Field label="Currency" error={fieldError('currency')}>
            <Select value={form.currency} onChange={set('currency')}>
              {currencies.map((c) => <option key={c}>{c}</option>)}
            </Select>
          </Field>
        </div>
        {error instanceof ApiError && Object.keys(error.fields).length === 0 && <ErrorNote error={error} />}
        {error !== null && !(error instanceof ApiError) && <ErrorNote error={error} />}
        <Button type="submit" busy={busy} className="btn-block">Create business</Button>
      </form>
      <p className="muted small center">
        Already have an account? <Link to="/login" className="link">Sign in</Link>
      </p>
    </AuthCard>
  );
}
