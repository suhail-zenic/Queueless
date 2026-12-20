export type Role = 'Owner' | 'Staff';
export type BookingStatus = 'PendingPayment' | 'Confirmed' | 'Completed' | 'Cancelled' | 'NoShow' | 'Expired';
export type PaymentStatus = 'NotRequired' | 'Pending' | 'Paid';
export type BookingAction = 'Complete' | 'NoShow' | 'Cancel';

export interface SessionUser {
  id: string;
  fullName: string;
  email: string;
  role: Role;
  staffMemberId: string | null;
  tenantId: string;
  businessName: string;
  businessSlug: string;
}

export interface Session {
  accessToken: string;
  accessTokenExpiresAt: string;
  user: SessionUser;
}

export interface Service {
  id: string;
  name: string;
  description: string | null;
  durationMinutes: number;
  bufferMinutes: number;
  price: number;
  color: string;
  isActive: boolean;
  requiresPrepayment: boolean;
  staffIds: string[];
}

export interface Hours {
  day: number; // 0 = Sunday
  start: string; // HH:mm
  end: string;
}

export interface Staff {
  id: string;
  name: string;
  title: string | null;
  email: string | null;
  color: string;
  isActive: boolean;
  hasLogin: boolean;
  serviceIds: string[];
  hours: Hours[];
}

export interface Booking {
  id: string;
  reference: string;
  status: BookingStatus;
  paymentStatus: PaymentStatus;
  startsAt: string;
  endsAt: string;
  serviceId: string;
  serviceName: string;
  serviceColor: string;
  staffMemberId: string;
  staffName: string;
  customerName: string;
  customerEmail: string;
  customerPhone: string | null;
  notes: string | null;
  price: number;
  currency: string;
  createdAt: string;
  cancellationReason: string | null;
}

export interface Paged<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

export interface Dashboard {
  currency: string;
  timeZoneId: string;
  todayBookings: number;
  upcomingWeek: number;
  revenueThisMonth: number;
  revenueLastMonth: number;
  cancellationRate: number;
  noShowRate: number;
  daily: { date: string; booked: number; cancelled: number; revenue: number }[];
  topServices: { name: string; color: string; bookings: number; revenue: number }[];
  utilisation: { staffId: string; name: string; color: string; bookedMinutes: number; availableMinutes: number; percent: number }[];
  todayAgenda: Booking[];
}

export interface Settings {
  name: string;
  slug: string;
  description: string | null;
  phone: string | null;
  address: string | null;
  timeZoneId: string;
  currency: string;
  brandColor: string;
  slotIntervalMinutes: number;
  minNoticeMinutes: number;
  maxAdvanceDays: number;
  cancellationNoticeHours: number;
}

export interface Notification {
  id: string;
  type: 'BookingConfirmed' | 'BookingReminder' | 'BookingCancelled' | 'PaymentRequested';
  recipient: string;
  subject: string;
  body: string;
  status: 'Pending' | 'Sent' | 'Skipped' | 'Failed';
  attempts: number;
  availableAt: string;
  processedAt: string | null;
  lastError: string | null;
  createdAt: string;
}

export interface PublicBusiness {
  name: string;
  slug: string;
  description: string | null;
  phone: string | null;
  address: string | null;
  timeZoneId: string;
  currency: string;
  brandColor: string;
  maxAdvanceDays: number;
  cancellationNoticeHours: number;
  services: { id: string; name: string; description: string | null; durationMinutes: number; price: number; requiresPrepayment: boolean; staffIds: string[] }[];
  staff: { id: string; name: string; title: string | null; color: string }[];
}

export interface Availability {
  date: string;
  timeZoneId: string;
  slots: { startsAt: string; localTime: string; availableStaff: number }[];
}

export interface BookingCreated {
  reference: string;
  manageToken: string;
  status: BookingStatus;
  startsAt: string;
  checkoutUrl: string | null;
}

export interface ManagedBooking {
  reference: string;
  status: BookingStatus;
  paymentStatus: PaymentStatus;
  startsAt: string;
  endsAt: string;
  serviceName: string;
  staffName: string;
  businessName: string;
  businessSlug: string;
  businessAddress: string | null;
  timeZoneId: string;
  price: number;
  currency: string;
  customerName: string;
  canCancel: boolean;
  cancellationNoticeHours: number;
  paymentSimulated: boolean;
}

export interface Meta {
  paymentsSimulated: boolean;
  demo: { slug: string; ownerEmail: string; staffEmail: string; password: string } | null;
}
