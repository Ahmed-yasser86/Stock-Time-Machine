import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { PriceChart } from './PriceChart';
import type { PricePoint } from '../types';

const point = (date: string, close: number): PricePoint => ({
  date,
  open: close,
  high: close,
  low: close,
  close,
  volume: 1_000,
});

describe('PriceChart', () => {
  it('reports ascending dates even when the caller passes descending data', () => {
    render(
      <PriceChart
        data={[point('2020-01-03', 3), point('2020-01-02', 2), point('2020-01-01', 1)]}
        label="AAA"
      />,
    );

    expect(
      screen.getByRole('img', { name: 'AAA: closing prices from January 1, 2020 to January 3, 2020' }),
    ).toBeInTheDocument();
  });

  it('lists every marker in text, including ones with no price bar', () => {
    render(
      <PriceChart
        data={[point('2020-01-02', 2), point('2020-01-03', 3)]}
        label="AAA"
        markers={[
          { date: '2020-01-03', label: '10-K filed' },
          { date: '2020-01-04', label: '8-K filed' },
        ]}
      />,
    );

    const markers = screen.getByRole('list', { name: 'Chart markers' });
    expect(markers).toHaveTextContent('January 3, 2020 · 10-K filed');
    expect(markers).toHaveTextContent('January 4, 2020 · 8-K filed (no price bar that day)');
  });
});
