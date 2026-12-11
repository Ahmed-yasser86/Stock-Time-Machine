import { describe, expect, it } from 'vitest';
import { ApiError, apiErrorMessage } from './api';

describe('apiErrorMessage', () => {
  it('returns the message of an ApiError', () => {
    const err = new ApiError('The investigation service is unreachable.', 0, null);

    expect(apiErrorMessage(err, 'Sign in failed.')).toBe('The investigation service is unreachable.');
  });

  it('returns the message of a plain Error', () => {
    expect(apiErrorMessage(new Error('Network down'), 'Sign in failed.')).toBe('Network down');
  });

  it('falls back for unknown values', () => {
    expect(apiErrorMessage('boom', 'Sign in failed.')).toBe('Sign in failed.');
    expect(apiErrorMessage(null, 'Sign in failed.')).toBe('Sign in failed.');
  });

  it('falls back when the error carries no message', () => {
    expect(apiErrorMessage(new ApiError('', 500, null), 'Sign in failed.')).toBe('Sign in failed.');
    expect(apiErrorMessage(new Error(''), 'Sign in failed.')).toBe('Sign in failed.');
  });
});

describe('ApiError', () => {
  it('keeps the status and problem details', () => {
    const problem = { title: 'Unauthorized', detail: 'Invalid username or password.', status: 401 };
    const err = new ApiError('Invalid username or password.', 401, problem);

    expect(err).toBeInstanceOf(Error);
    expect(err.name).toBe('Error');
    expect(err.message).toBe('Invalid username or password.');
    expect(err.status).toBe(401);
    expect(err.problem).toEqual(problem);
  });
});
