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
      screen.getByRole('img', { name: 'AAA: closing prices from 2020-01-01 to 2020-01-03' }),
    ).toBeInTheDocument();
  });
});
