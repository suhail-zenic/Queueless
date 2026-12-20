import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, BellRing, BookOpen, CalendarCheck2, CreditCard, Gauge, Lock, ShieldCheck, Users } from 'lucide-react';
import { api } from '../api/client';
import type { Meta } from '../api/types';
import { Logo } from '../components/Logo';

const features = [
  { icon: CalendarCheck2, title: 'Real-time availability', text: 'Slots are computed from staff hours, buffers, notice rules and time zones, including daylight-saving days.' },
  { icon: ShieldCheck, title: 'No double bookings, ever', text: 'A Postgres exclusion constraint guarantees two customers can never take the same chair, even at the same millisecond.' },
  { icon: CreditCard, title: 'Deposits with Stripe', text: 'Premium services require payment up front. Unpaid holds expire automatically and free the slot.' },
  { icon: BellRing, title: 'Reliable reminders', text: 'Confirmations and 24-hour reminders go through a transactional outbox with retries and backoff.' },
  { icon: Users, title: 'Multi-tenant teams', text: 'Every business is isolated. Owners manage the setup; staff see only their own appointments.' },
  { icon: Gauge, title: 'Insightful dashboard', text: 'Revenue, utilisation, cancellations and no-shows at a glance, in the business’s own time zone.' },
];

export function Landing() {
  const { data: meta } = useQuery({ queryKey: ['meta'], queryFn: () => api.get<Meta>('/api/meta') });

  return (
    <div className="landing">
      <div className="landing-nav-wrap">
        <header className="landing-nav">
          <Logo />
          <nav>
            <a href="/scalar" className="nav-docs" title="Interactive API reference">
              <BookOpen size={15} />
              <span className="nav-docs-label">API docs</span>
            </a>
            <span className="nav-divider" aria-hidden="true" />
            <Link to="/login" className="btn btn-ghost nav-signin">Sign in</Link>
            <Link to="/register" className="btn btn-primary nav-cta">
              Start free <ArrowRight size={15} />
            </Link>
          </nav>
        </header>
      </div>

      <section className="hero">
        <span className="eyebrow">Booking software for salons, clinics &amp; studios</span>
        <h1>
          Fill your calendar.<br />
          <span className="gradient-text">Skip the phone tag.</span>
        </h1>
        <p className="hero-sub">
          QueueLess gives every business a beautiful booking page, takes deposits, sends reminders and keeps the whole team
          in sync, so you can focus on your clients.
        </p>
        <div className="hero-actions">
          <Link to={`/book/${meta?.demo?.slug ?? 'glow-studio'}`} className="btn btn-primary btn-lg">
            Book as a customer <ArrowRight size={18} />
          </Link>
          <Link to="/login" className="btn btn-secondary btn-lg">Open the business dashboard</Link>
        </div>

        {meta?.demo && (
          <div className="demo-card">
            <Lock size={16} />
            <div>
              <strong>Demo accounts</strong>
              <span>
                Owner <code>{meta.demo.ownerEmail}</code> · Staff <code>{meta.demo.staffEmail}</code> · Password <code>{meta.demo.password}</code>
              </span>
            </div>
          </div>
        )}
      </section>

      <section className="feature-grid">
        {features.map(({ icon: Icon, title, text }) => (
          <article key={title} className="feature">
            <div className="feature-icon"><Icon size={20} /></div>
            <h3>{title}</h3>
            <p>{text}</p>
          </article>
        ))}
      </section>

      <footer className="landing-footer">
        Built with ASP.NET Core 10, EF Core, PostgreSQL, React &amp; TanStack Query ·{' '}
        <a href="https://github.com/suhail-zenic/Queueless" className="link">Source on GitHub</a>
      </footer>
    </div>
  );
}
