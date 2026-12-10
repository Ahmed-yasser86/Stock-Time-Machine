import { API_BASE, ApiError } from './api';
import type { ProblemDetails } from '../types';

export interface AuthState {
  hasUsers: boolean;
  authenticated: boolean;
  username: string | null;
}

export interface AuthResponse {
  token: string;
  expiresAt: string;
  username: string;
}

async function call<T>(path: string, method: 'GET' | 'POST', body?: unknown): Promise<T> {
  let resp: Response;
  try {
    resp = await fetch(`${API_BASE}${path}`, {
      method,
      credentials: 'include',
      headers: {
        Accept: 'application/json',
        ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new ApiError('The investigation service is unreachable. Check that the backend is running and try again.', 0, null);
  }
  if (!resp.ok) {
    let problem: ProblemDetails | null = null;
    try {
      problem = (await resp.json()) as ProblemDetails;
    } catch {
      /* non-JSON error body */
    }
    throw new ApiError(problem?.detail || resp.statusText || 'Request failed', resp.status, problem);
  }
  if (resp.status === 204) return undefined as T;
  return (await resp.json()) as T;
}

export const authState = () => call<AuthState>('/api/auth/state', 'GET');
export const setupAccount = (username: string, password: string) =>
  call<AuthResponse>('/api/auth/setup', 'POST', { username, password });
export const login = (username: string, password: string) =>
  call<AuthResponse>('/api/auth/login', 'POST', { username, password });
export const logout = () => call<void>('/api/auth/logout', 'POST');
