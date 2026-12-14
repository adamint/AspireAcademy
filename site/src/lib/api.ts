// Browser-side client. Lessons and curriculum navigation are static.
const apiUrl = (import.meta.env.PUBLIC_API_URL || 'https://api.learnaspire.dev').replace(/\/$/, '');
const tokenKey = 'aspire-academy-token';
const accountChange = 'academy-account-change';

export interface Profile {
  login: string;
  name: string | null;
  avatarUrl: string | null;
  xp: number;
  lessons: string[];
  challenges: string[];
  achievements: Record<string, string>;
}

export interface Milestone {
  id: string;
  title: string;
  description: string;
  icon: string;
  type: 'lessons' | 'challenges' | 'track' | 'challenge';
  count?: number;
  track?: string;
  challenge?: string;
}

export type ProfileState =
  | { kind: 'signed-in'; profile: Profile }
  | { kind: 'signed-out' | 'expired' | 'unavailable' };

export class ApiError extends Error {
  constructor(readonly status: number) {
    super(`Academy API returned ${status}`);
  }
}

let profileRequest: { token: string; result: Promise<ProfileState> } | undefined;

const getToken = () => localStorage.getItem(tokenKey);
export const setToken = (token: string) => {
  localStorage.setItem(tokenKey, token);
  profileRequest = undefined;
  window.dispatchEvent(new Event(accountChange));
};
export const signOut = () => {
  localStorage.removeItem(tokenKey);
  profileRequest = undefined;
  window.dispatchEvent(new Event(accountChange));
};

const returnKey = 'aspire-academy-return';
const nonceKey = 'aspire-academy-nonce';

export function signInHref() {
  return `/signin/?returnTo=${encodeURIComponent(location.pathname + location.search)}`;
}

function safeReturn(value: string | null) {
  if (!value) return '/dashboard/';
  try {
    const url = new URL(value, location.origin);
    if (url.origin === location.origin && !/^\/signin\/?$/.test(url.pathname)) return url.href;
  } catch {
    // Use the dashboard when the return destination is invalid.
  }
  return '/dashboard/';
}

export function finishSignIn(token: string, nonce: string | null) {
  const expected = sessionStorage.getItem(nonceKey);
  const returnTo = sessionStorage.getItem(returnKey);
  sessionStorage.removeItem(nonceKey);
  sessionStorage.removeItem(returnKey);
  if (!nonce || nonce !== expected) return false;
  setToken(token);
  location.replace(safeReturn(returnTo));
  return true;
}

export async function startSignIn(returnTo: string | null) {
  const options = await api<{ oauthConfigured: boolean; devLoginEnabled: boolean }>('/auth/status', { cache: 'no-store' });
  if (options.oauthConfigured === false && options.devLoginEnabled === true) {
    const login = prompt('Dev sign-in: pick a username')?.trim();
    if (!login) return 'cancelled';
    const { token } = await api<{ token: string }>('/auth/dev', { method: 'POST', body: JSON.stringify({ login }) });
    setToken(token);
    location.replace(safeReturn(returnTo));
    return 'redirecting';
  }
  if (options.oauthConfigured !== true) return 'not-configured';

  // Only accept a token from a sign-in this tab started.
  const nonce = crypto.randomUUID();
  sessionStorage.setItem(nonceKey, nonce);
  sessionStorage.setItem(returnKey, safeReturn(returnTo));
  const callback = `${location.origin}/signin/?nonce=${nonce}`;
  location.assign(`${apiUrl}/auth/github/start?returnTo=${encodeURIComponent(callback)}`);
  return 'redirecting';
}

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  const token = getToken();
  if (init.body) headers.set('content-type', 'application/json');
  if (token && path.startsWith('/api/me')) headers.set('authorization', `Bearer ${token}`);
  const response = await fetch(`${apiUrl}${path}`, {
    ...init,
    headers,
    signal: init.signal ?? AbortSignal.timeout(10_000),
  });
  if (response.status === 401 && headers.has('authorization') && getToken() === token && token) {
    profileRequest = { token, result: Promise.resolve({ kind: 'expired' }) };
    window.dispatchEvent(new Event(accountChange));
  }
  if (!response.ok) throw new ApiError(response.status);
  return response.status === 204 ? (undefined as T) : response.json();
}

export function getProfile(refresh = false): Promise<ProfileState> {
  const token = getToken();
  if (!token) return Promise.resolve({ kind: 'signed-out' });
  if (refresh || profileRequest?.token !== token) {
    const result = api<Profile>('/api/me', { cache: 'no-store' }).then(
      (profile): ProfileState => ({ kind: 'signed-in', profile }),
      (error): ProfileState => ({
        kind: error instanceof ApiError && error.status === 401 ? 'expired' : 'unavailable',
      }),
    );
    profileRequest = { token, result };
  }
  return profileRequest.result;
}

export async function completeLesson(key: string) {
  const token = getToken();
  const result = await api<{ xp: number; newAchievements: string[]; profile: Profile }>(
    `/api/me/lessons/${key}/complete`, { method: 'POST' },
  );
  if (token && getToken() === token) {
    profileRequest = { token, result: Promise.resolve({ kind: 'signed-in', profile: result.profile }) };
    window.dispatchEvent(new Event(accountChange));
  }
  return result;
}

export async function paintAccountLinks() {
  for (const link of document.querySelectorAll<HTMLAnchorElement>('[data-account-signin], [data-sync-signin]')) {
    link.href = signInHref();
  }
  const state = await getProfile();
  for (const link of document.querySelectorAll<HTMLElement>('[data-account-signin]')) {
    link.hidden = state.kind === 'signed-in';
  }
  for (const button of document.querySelectorAll<HTMLElement>('[data-account-signout]')) {
    button.hidden = state.kind !== 'signed-in';
  }
}
