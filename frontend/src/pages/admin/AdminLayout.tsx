import { NavLink, Outlet } from 'react-router-dom';
import { Bell, CalendarDays, ExternalLink, LayoutDashboard, ListChecks, LogOut, Scissors, Settings, Users } from 'lucide-react';
import { useAuth } from '../../auth/AuthContext';
import { Logo } from '../../components/Logo';
import { Avatar } from '../../components/ui';

export function AdminLayout() {
  const { user, isOwner, logout } = useAuth();
  if (!user) return null;

  const links = [
    { to: '/app', label: 'Dashboard', icon: LayoutDashboard, end: true },
    { to: '/app/calendar', label: 'Calendar', icon: CalendarDays },
    { to: '/app/bookings', label: 'Bookings', icon: ListChecks },
    { to: '/app/services', label: 'Services', icon: Scissors },
    { to: '/app/staff', label: 'Team', icon: Users },
    { to: '/app/notifications', label: 'Emails', icon: Bell },
    ...(isOwner ? [{ to: '/app/settings', label: 'Settings', icon: Settings }] : []),
  ];

  return (
    <div className="shell">
      <aside className="sidebar">
        <Logo to="/app" />
        <div className="business-card">
          <span className="muted small">Business</span>
          <strong>{user.businessName}</strong>
          <a href={`/book/${user.businessSlug}`} target="_blank" rel="noreferrer" className="link small">
            Booking page <ExternalLink size={12} />
          </a>
        </div>
        <nav>
          {links.map(({ to, label, icon: Icon, end }) => (
            <NavLink key={to} to={to} end={end} className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}>
              <Icon size={18} /> {label}
            </NavLink>
          ))}
        </nav>
        <div className="sidebar-user">
          <Avatar name={user.fullName} color="#4f46e5" />
          <div>
            <strong>{user.fullName}</strong>
            <span className="muted small">{user.role === 'Owner' ? 'Owner' : 'Staff'}</span>
          </div>
          <button className="icon-btn" onClick={() => void logout()} aria-label="Sign out" title="Sign out">
            <LogOut size={18} />
          </button>
        </div>
      </aside>
      <main className="content">
        <Outlet />
      </main>
    </div>
  );
}
