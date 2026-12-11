import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import Methodology from './Methodology';
import { api } from '../lib/api';

vi.mock('../lib/api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../lib/api')>();
  return {
    ...actual,
    api: { ...actual.api, methodology: vi.fn() },
  };
});

function renderPage() {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter>
        <Methodology />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('Methodology page', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('renders the document returned by the API', async () => {
    vi.mocked(api.methodology).mockResolvedValue({
      title: 'How the reconstruction works',
      intro: 'Every answer is bounded by what was knowable on the chosen date.',
      sections: [
        { heading: 'Temporal boundary', body: 'News is cut off at 23:59 US/Eastern.' },
        { heading: 'Sources', body: 'SEC EDGAR, Alpha Vantage and the selected news source.' },
      ],
    });

    renderPage();

    expect(
      await screen.findByRole('heading', { name: 'How the reconstruction works' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText('Every answer is bounded by what was knowable on the chosen date.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Temporal boundary' })).toBeInTheDocument();
    expect(screen.getByText('News is cut off at 23:59 US/Eastern.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Sources' })).toBeInTheDocument();
    expect(screen.getByText('SEC EDGAR, Alpha Vantage and the selected news source.')).toBeInTheDocument();
    expect(api.methodology).toHaveBeenCalledTimes(1);
  });

  it('shows the error state when the document cannot be loaded', async () => {
    vi.mocked(api.methodology).mockRejectedValue(new Error('Methodology unavailable'));

    renderPage();

    expect(await screen.findByText('Methodology unavailable')).toBeInTheDocument();
    expect(screen.getByText('Something went wrong')).toBeInTheDocument();
  });
});
