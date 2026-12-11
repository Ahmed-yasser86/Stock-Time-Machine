import { CartesianGrid, Line, LineChart, ReferenceDot, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { fmtDate, fmtDateShort, fmtMoney } from '../lib/format';
import type { PricePoint } from '../types';

export interface ChartMarker {
  date: string;
  label: string;
}

/**
 * Single-question price chart: "how did the close move across these dates?"
 * Event markers (filings, simulation exit) are visual annotations only —
 * every marker is also listed in text below the chart, including markers
 * whose date has no price bar (weekend/holiday), so nothing is silently lost.
 */
export function PriceChart({
  data,
  label,
  color = '#0c5b66',
  markers = [],
}: {
  data: PricePoint[];
  label: string;
  color?: string;
  markers?: ChartMarker[];
}) {
  const asc = [...data].sort((a, b) => (a.date < b.date ? -1 : 1));
  const values = asc.map((p) => p.close).filter((v) => Number.isFinite(v));
  const min = values.length > 0 ? Math.min(...values) : 0;
  const max = values.length > 0 ? Math.max(...values) : 0;
  const pad = (max - min) * 0.1 || 1;
  // Whole-dollar ticks collapse low-priced symbols into one repeated label.
  const tickMoney = (v: number) => (max < 10 ? `$${v.toFixed(2)}` : max < 100 ? `$${v.toFixed(1)}` : `$${Math.round(v)}`);
  const closeByDate = new Map(asc.map((p) => [p.date, p.close]));
  const plotted = markers.filter((m) => closeByDate.has(m.date));

  return (
    <div>
      <div
        role="img"
        aria-label={`${label}: closing prices from ${fmtDate(asc[0]?.date)} to ${fmtDate(asc[asc.length - 1]?.date)}`}
      >
        <ResponsiveContainer width="100%" height={220}>
          <LineChart data={asc} margin={{ top: 12, right: 8, bottom: 0, left: 0 }}>
            <CartesianGrid stroke="#e8e1d1" strokeDasharray="3 3" vertical={false} />
            <XAxis
              dataKey="date"
              tickFormatter={(d) => fmtDateShort(typeof d === 'string' || typeof d === 'number' ? String(d) : '')}
              tick={{ fill: '#646c7c', fontSize: 11 }}
              axisLine={{ stroke: '#ddd3bf' }}
              tickLine={false}
              minTickGap={32}
            />
            <YAxis
              domain={[min - pad, max + pad]}
              tickFormatter={tickMoney}
              tick={{ fill: '#646c7c', fontSize: 11 }}
              axisLine={false}
              tickLine={false}
              width={48}
            />
            <Tooltip
              contentStyle={{ background: '#ffffff', border: '1px solid #ddd3bf', borderRadius: 8, fontSize: 12, color: '#1a1f2b' }}
              labelFormatter={(d) => fmtDateShort(typeof d === 'string' || typeof d === 'number' ? String(d) : '')}
              formatter={(value) => [fmtMoney(value as number), 'Close']}
            />
            <Line type="monotone" dataKey="close" stroke={color} strokeWidth={2} dot={false} />
            {plotted.map((m) => (
              <ReferenceDot
                key={`${m.date}-${m.label}`}
                x={m.date}
                y={closeByDate.get(m.date)}
                r={4}
                fill="#c14a09"
                stroke="#ffffff"
                strokeWidth={1.5}
              />
            ))}
          </LineChart>
        </ResponsiveContainer>
      </div>
      {markers.length > 0 && (
        <ul className="mt-1 flex flex-wrap gap-x-3 gap-y-1 text-[11px] text-fg-dim" aria-label="Chart markers">
          {markers.map((m) => (
            <li key={`${m.date}-${m.label}`}>
              <span aria-hidden="true" className="text-temporal">●</span> {fmtDate(m.date)} · {m.label}
              {!closeByDate.has(m.date) && ' (no price bar that day)'}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
