import { createContext, useCallback, useContext, useEffect, useState, type FormEvent, type ReactNode } from 'react';
import { History, LockKeyhole } from 'lucide-react';
import { Alert, AlertDescription } from './ui/alert';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { Label } from './ui/label';
import { apiErrorMessage } from '../lib/api';
import { authState, login, logout, setupAccount, type AuthState } from '../lib/auth';

interface AuthContextValue {
  username: string;
  signOut: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue>({ username: '', signOut: async () => {} });
export const useAuth = () => useContext(AuthContext);

// First-run setup and sign-in for the local workspace. Registration closes
// once the first account exists; the session is an httpOnly JWT cookie, so
// EventSource streams authenticate too.
export function AuthGate({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState | null>(null);
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      setState(await authState());
    } catch (e) {
      setError(apiErrorMessage(e, 'The investigation service is unreachable.'));
      setState({ hasUsers: true, authenticated: false, username: null });
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError('');
    try {
      if (state && !state.hasUsers) await setupAccount(username, password);
      else await login(username, password);
      setPassword('');
      await load();
    } catch (err) {
      setError(apiErrorMessage(err, 'Sign in failed.'));
    } finally {
      setBusy(false);
    }
  };

  const signOut = async () => {
    try {
      await logout();
    } finally {
      setState({ hasUsers: true, authenticated: false, username: null });
    }
  };

  if (!state) {
    return (
      <div className="flex min-h-screen items-center justify-center bg-bg text-sm text-fg-muted">
        Opening the research workspace…
      </div>
    );
  }

  if (!state.authenticated) {
    const firstRun = !state.hasUsers;
    return (
      <div className="flex min-h-screen flex-col items-center justify-center bg-bg px-4 py-10">
        <div className="mb-6 flex items-center gap-2">
          <span className="flex size-9 items-center justify-center rounded-lg bg-primary">
            <History className="size-5 text-primary-foreground" aria-hidden="true" />
          </span>
          <span className="font-display text-xl font-semibold tracking-tight">Stock Time Machine</span>
        </div>
        <form
          onSubmit={submit}
          className="w-full max-w-sm space-y-5 rounded-xl border border-border bg-surface p-6 shadow-sm"
        >
          <div className="space-y-1">
            <p className="text-lg font-medium">{firstRun ? 'Create the first account' : 'Sign in'}</p>
            <p className="text-sm text-fg-muted">
              {firstRun
                ? 'This workspace has no account yet. Create one to open it.'
                : 'Your research workspace is private to this account.'}
            </p>
          </div>
          {firstRun && (
            <p className="rounded-lg border border-border-subtle bg-surface-raised px-3 py-2 text-xs text-fg-muted">
              The account is stored locally in this workspace database, and registration closes
              after it is created.
            </p>
          )}
          <div className="space-y-1.5">
            <Label htmlFor="auth-username">Username</Label>
            <Input
              id="auth-username"
              autoComplete="username"
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              required
              minLength={3}
            />
          </div>
          <div className="space-y-1.5">
            <Label htmlFor="auth-password">Password</Label>
            <Input
              id="auth-password"
              type="password"
              autoComplete={firstRun ? 'new-password' : 'current-password'}
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              required
              minLength={8}
            />
          </div>
          {error && (
            <Alert variant="destructive">
              <AlertDescription>{error}</AlertDescription>
            </Alert>
          )}
          <Button type="submit" className="w-full" disabled={busy}>
            <LockKeyhole aria-hidden="true" />
            {busy ? 'Please wait…' : firstRun ? 'Create account' : 'Sign in'}
          </Button>
        </form>
      </div>
    );
  }

  return (
    <AuthContext.Provider value={{ username: state.username ?? '', signOut }}>
      {children}
    </AuthContext.Provider>
  );
}
