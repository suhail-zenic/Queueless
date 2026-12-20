import type { Session } from './types';

/** An RFC 7807 problem response, with per-field validation errors when present. */
export class ApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
    public readonly code?: string,
    public readonly fields: Record<string, string[]> = {},
  ) {
    super(message);
  }

  field(name: string): string | undefined {
    const key = Object.keys(this.fields).find((k) => k.toLowerCase() === name.toLowerCase());
    return key ? this.fields[key][0] : undefined;
  }
}

/**
 * The access token lives only in memory (never localStorage), so injected scripts can't steal a
 * long-lived credential. The refresh token is an HttpOnly cookie the browser sends to /api/auth.
 */
let accessToken: string | null = null;
let onSessionChange: (s: Session | null) => void = () => {};
let refreshing: Promise<Session | null> | null = null;

export function setAccessToken(token: string | null) {
  accessToken = token;
}

export function onSession(listener: (s: Session | null) => void) {
  onSessionChange = listener;
}

/** Exchanges the refresh cookie for a new session. Concurrent callers share one request. */
export function refreshSession(): Promise<Session | null> {
  refreshing ??= fetch('/api/auth/refresh', { method: 'POST', credentials: 'same-origin' })
    .then(async (r) => (r.status === 200 ? ((await r.json()) as Session) : null)) // 204: no session
    .catch(() => null)
    .then((session) => {
      accessToken = session?.accessToken ?? null;
      onSessionChange(session);
      return session;
    })
    .finally(() => {
      refreshing = null;
    });
  return refreshing;
}

async function send<T>(method: string, url: string, body?: unknown, retry = true): Promise<T> {
  const headers: Record<string, string> = {};
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (accessToken) headers.Authorization = `Bearer ${accessToken}`;

  const response = await fetch(url, {
    method,
    headers,
    credentials: 'same-origin',
    body: body === undefined ? undefined : JSON.stringify(body),
  });

  // Access tokens are short-lived: refresh once and replay the request.
  if (response.status === 401 && retry && accessToken && !url.startsWith('/api/auth/')) {
    const session = await refreshSession();
    if (session) return send<T>(method, url, body, false);
  }

  if (!response.ok) throw await toError(response);
  if (response.status === 204) return undefined as T;
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

async function toError(response: Response): Promise<ApiError> {
  try {
    const p = await response.json();
    return new ApiError(response.status, p.title ?? p.detail ?? response.statusText, p.code, p.errors ?? {});
  } catch {
    const message = response.status === 429 ? 'Too many attempts. Please wait a minute and try again.' : `Request failed (${response.status})`;
    return new ApiError(response.status, message);
  }
}

export const api = {
  get: <T>(url: string) => send<T>('GET', url),
  post: <T>(url: string, body?: unknown) => send<T>('POST', url, body ?? {}),
  put: <T>(url: string, body: unknown) => send<T>('PUT', url, body),
  del: <T>(url: string) => send<T>('DELETE', url),
};

export function qs(params: Record<string, string | number | boolean | null | undefined>) {
  const search = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') search.set(k, String(v));
  const s = search.toString();
  return s ? `?${s}` : '';
}
