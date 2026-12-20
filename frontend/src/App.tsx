import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import type { ReactNode } from 'react';
import { useAuth } from './auth/AuthContext';
import { Spinner } from './components/ui';
import { Landing } from './pages/Landing';
import { Login, Register } from './pages/Auth';
import { AdminLayout } from './pages/admin/AdminLayout';
import { DashboardPage } from './pages/admin/Dashboard';
import { CalendarPage } from './pages/admin/Calendar';
import { BookingsPage } from './pages/admin/Bookings';
import { ServicesPage } from './pages/admin/Services';
import { StaffPage } from './pages/admin/Staff';
import { SettingsPage } from './pages/admin/Settings';
import { NotificationsPage } from './pages/admin/Notifications';
import { BookingWizard } from './pages/public/BookingWizard';
import { ManageBooking } from './pages/public/ManageBooking';

function RequireAuth({ children }: { children: ReactNode }) {
  const { user, ready } = useAuth();
  const location = useLocation();
  if (!ready) return <div className="center-screen"><Spinner /></div>;
  if (!user) return <Navigate to="/login" replace state={{ from: location.pathname }} />;
  return children;
}

function GuestOnly({ children }: { children: ReactNode }) {
  const { user, ready } = useAuth();
  if (!ready) return <div className="center-screen"><Spinner /></div>;
  return user ? <Navigate to="/app" replace /> : children;
}

export function App() {
  return (
    <Routes>
      <Route path="/" element={<Landing />} />
      <Route path="/login" element={<GuestOnly><Login /></GuestOnly>} />
      <Route path="/register" element={<GuestOnly><Register /></GuestOnly>} />
      <Route path="/book/:slug" element={<BookingWizard />} />
      <Route path="/booking/:reference" element={<ManageBooking />} />
      <Route path="/app" element={<RequireAuth><AdminLayout /></RequireAuth>}>
        <Route index element={<DashboardPage />} />
        <Route path="calendar" element={<CalendarPage />} />
        <Route path="bookings" element={<BookingsPage />} />
        <Route path="services" element={<ServicesPage />} />
        <Route path="staff" element={<StaffPage />} />
        <Route path="settings" element={<SettingsPage />} />
        <Route path="notifications" element={<NotificationsPage />} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}
