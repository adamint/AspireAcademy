// Browser-side client for the Aspire Academy API. Lesson pages are static; only these calls are live.
export const apiUrl = (import.meta.env.PUBLIC_API_URL || 'https://api.learnaspire.dev').replace(/\/$/, '');

const tokenKey = 'aspire-academy-token';

export interface Profile {
  login: string;
  name: string | null;
  avatarUrl: string | null;
  xp: number;
  weeklyXp: number;
  level: number;
  levelXp: number;
  nextLevelXp: number | null;
  streak: number;
  longestStreak: number;
  hideFromLeaderboard: boolean;
  lessons: string[];
  challenges: string[];
  quizzes: string[];
  achievements: Record<string, string>;
}

export interface LeaderboardEntry {
  rank: number;
  login: string;
  avatarUrl: string | null;
  xp: number;
  level: number;
}

export const getToken = () => localStorage.getItem(tokenKey);
export const setToken = (token: string) => localStorage.setItem(tokenKey, token);
export const signOut = () => {
  localStorage.removeItem(tokenKey);
  cachedProfile = undefined;
};

export async function startSignIn() {
  // `astro dev` under the AppHost uses the API's dev login, so you don't need a GitHub OAuth app locally.
  if (import.meta.env.DEV) {
    const login = prompt('Dev sign-in: pick any username');
    if (!login) return;
    const { token } = await api<{ token: string }>('/auth/dev', { method: 'POST', body: JSON.stringify({ login }) });
    setToken(token);
    location.reload();
    return;
  }
  // The nonce ties the token that comes back to a sign-in this tab started, so a crafted
  // /signin/#token=... link can't sign you in to someone else's account.
  const nonce = crypto.randomUUID();
  sessionStorage.setItem('aspire-academy-return', location.href);
  sessionStorage.setItem('aspire-academy-nonce', nonce);
  const returnTo = `${location.origin}/signin/?nonce=${nonce}`;
  location.href = `${apiUrl}/auth/github/start?returnTo=${encodeURIComponent(returnTo)}`;
}

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const token = getToken();
  const response = await fetch(`${apiUrl}${path}`, {
    ...init,
    headers: {
      ...(init.body ? { 'content-type': 'application/json' } : {}),
      ...(token ? { authorization: `Bearer ${token}` } : {}),
      ...init.headers,
    },
  });
  if (response.status === 401) {
    signOut();
    throw new Error('signed-out');
  }
  if (!response.ok) {
    throw new Error(`${response.status} ${await response.text()}`);
  }
  return response.status === 204 ? (undefined as T) : response.json();
}

let cachedProfile: Promise<Profile | null> | undefined;

// One /api/me call per page, shared by every island.
export function getProfile(): Promise<Profile | null> {
  if (!getToken()) return Promise.resolve(null);
  cachedProfile ??= api<Profile>('/api/me').catch(() => null);
  return cachedProfile;
}

export const escape = (text: string) =>
  text.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!);
