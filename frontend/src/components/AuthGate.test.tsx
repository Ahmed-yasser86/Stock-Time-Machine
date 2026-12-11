import { fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthGate } from './AuthGate';
import { ApiError } from '../lib/api';
import { authState, login, setupAccount } from '../lib/auth';

vi.mock('../lib/auth', () => ({
  authState: vi.fn(),
  login: vi.fn(),
  setupAccount: vi.fn(),
  logout: vi.fn(),
}));

const mockedAuthState = vi.mocked(authState);
const mockedLogin = vi.mocked(login);
const mockedSetupAccount = vi.mocked(setupAccount);

function renderGate() {
  return render(
    <AuthGate>
      <p>Workspace content</p>
    </AuthGate>,
  );
}

async function fillCredentials(username = 'researcher', password = 'longenough') {
  fireEvent.change(await screen.findByLabelText('Username'), { target: { value: username } });
  fireEvent.change(screen.getByLabelText('Password'), { target: { value: password } });
}

describe('AuthGate', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('asks for the first account when the workspace has no users', async () => {
    mockedAuthState.mockResolvedValue({ hasUsers: false, authenticated: false, username: null });

    renderGate();

    expect(await screen.findByText('Create the first account')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /create account/i })).toBeInTheDocument();
  });

  it('shows the sign-in form when accounts already exist', async () => {
    mockedAuthState.mockResolvedValue({ hasUsers: true, authenticated: false, username: null });

    renderGate();

    expect(await screen.findByRole('button', { name: /sign in/i })).toBeInTheDocument();
    expect(screen.getByText('Your research workspace is private to this account.')).toBeInTheDocument();
  });

  it('renders the reason when sign-in fails', async () => {
    mockedAuthState.mockResolvedValue({ hasUsers: true, authenticated: false, username: null });
    mockedLogin.mockRejectedValue(
      new ApiError('Invalid username or password.', 401, {
        title: 'Unauthorized',
        detail: 'Invalid username or password.',
        status: 401,
      }),
    );

    renderGate();
    await fillCredentials();
    fireEvent.click(screen.getByRole('button', { name: /sign in/i }));

    expect(await screen.findByText('Invalid username or password.')).toBeInTheDocument();
    expect(mockedLogin).toHaveBeenCalledWith('researcher', 'longenough');
  });

  it('creates the first account and then opens the workspace', async () => {
    mockedAuthState.mockResolvedValueOnce({ hasUsers: false, authenticated: false, username: null });
    mockedSetupAccount.mockResolvedValue({
      token: 'token',
      expiresAt: '2099-01-01T00:00:00Z',
      username: 'researcher',
    });
    mockedAuthState.mockResolvedValueOnce({ hasUsers: true, authenticated: true, username: 'researcher' });

    renderGate();
    await fillCredentials();
    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(await screen.findByText('Workspace content')).toBeInTheDocument();
    expect(mockedSetupAccount).toHaveBeenCalledWith('researcher', 'longenough');
  });
});
