import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api, onSession, refreshSession, setAccessToken } from '../api/client';
import type { Session, SessionUser } from '../api/types';

interface AuthState {
  user: SessionUser | null;
  ready: boolean;
  isOwner: boolean;
  login: (email: string, password: string) => Promise<void>;
  register: (input: RegisterInput) => Promise<void>;
  logout: () => Promise<void>;
}

export interface RegisterInput {
  businessName: string;
  ownerName: string;
  email: string;
  password: string;
  timeZoneId: string;
  currency: string;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<SessionUser | null>(null);
  const [ready, setReady] = useState(false);
  const queryClient = useQueryClient();

  const apply = useCallback((session: Session | null) => {
    setAccessToken(session?.accessToken ?? null);
    setUser(session?.user ?? null);
  }, []);

  useEffect(() => {
    onSession((s) => setUser(s?.user ?? null));
    // Restore the session from the refresh cookie after a reload.
    refreshSession().finally(() => setReady(true));
  }, []);

  // Refresh a minute before the access token expires so requests rarely see a 401.
  useEffect(() => {
    if (!user) return;
    const timer = window.setInterval(() => void refreshSession(), 13 * 60 * 1000);
    return () => window.clearInterval(timer);
  }, [user]);

  const value = useMemo<AuthState>(
    () => ({
      user,
      ready,
      isOwner: user?.role === 'Owner',
      login: async (email, password) => apply(await api.post<Session>('/api/auth/login', { email, password })),
      register: async (input) => apply(await api.post<Session>('/api/auth/register', input)),
      logout: async () => {
        await api.post('/api/auth/logout').catch(() => {});
        apply(null);
        queryClient.clear();
      },
    }),
    [user, ready, apply, queryClient],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth must be used inside AuthProvider');
  return ctx;
}
