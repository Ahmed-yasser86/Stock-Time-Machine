import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { DimensionScores } from './DimensionScores';
import type { SimilarityContract, SimilarityDimension } from '../types';

function dim(over: Partial<SimilarityDimension>): SimilarityDimension {
  return {
    dimension: 'company_identity',
    label: 'Company identity',
    score: 0.42,
    primary: 'lexical_token_jaccard',
    secondary: {},
    n: 12,
    coverage: 1,
    nullPercentile: 0.5,
    nullN: 8,
    explanation: 'Token overlap between the two threads.',
    reason: null,
    ...over,
  };
}

const contract: SimilarityContract = {
  version: 'similarity-contract-v1',
  company: dim({
    secondary: { metadata_exact: 0 },
  }),
  event: dim({
    dimension: 'event_identity',
    label: 'Event identity (symbolic family set)',
    score: null,
    primary: 'symbolic_family_jaccard',
    secondary: { thread_bbm: 0.64 },
    n: 0,
    coverage: 0.5,
    nullPercentile: null,
    nullN: 0,
    explanation: 'No closed event family matched either thread.',
    reason: 'no event family matched',
  }),
  topical: dim({
    dimension: 'topical_relatedness',
    label: 'Topical relatedness (raw embedding)',
    score: 0.71,
    primary: 'raw_embedding_mean_cosine',
  }),
  stance: dim({
    dimension: 'stance',
    label: 'Stance',
    score: null,
    primary: 'unsupported',
    n: 0,
    coverage: 0,
    nullPercentile: null,
    nullN: 0,
    explanation:
      'the production article schema carries no stance field; an embedding cosine cannot measure it',
    reason:
      'the production article schema carries no stance field; an embedding cosine cannot measure it',
  }),
  negation: dim({
    dimension: 'negation',
    label: 'Negation',
    score: null,
    primary: 'unsupported',
    n: 0,
    coverage: 0,
    nullPercentile: null,
    nullN: 0,
    explanation:
      'the production article schema carries no negation field; an embedding cosine cannot measure it',
    reason:
      'the production article schema carries no negation field; an embedding cosine cannot measure it',
  }),
  temporal: dim({
    dimension: 'temporal_status',
    label: 'Temporal status',
    score: null,
    primary: 'unsupported',
    n: 0,
    coverage: 0,
    nullPercentile: null,
    nullN: 0,
    explanation:
      'the production article schema carries no temporal-status field for a compared pair',
    reason:
      'the production article schema carries no temporal-status field for a compared pair',
  }),
  narrative: dim({
    dimension: 'narrative_framing',
    label: 'Narrative / framing',
    score: null,
    primary: 'unsupported',
    n: 0,
    coverage: 0,
    nullPercentile: null,
    nullN: 0,
    explanation:
      'no human narrative label exists and no framing view beat symbolic event matching; not shipped without labels',
    reason:
      'no human narrative label exists and no framing view beat symbolic event matching; not shipped without labels',
  }),
};

describe('DimensionScores', () => {
  it('names the contract version and states the rank-not-probability legend', () => {
    render(<DimensionScores contract={contract} />);

    const region = screen.getByRole('region', {
      name: /per-dimension similarity contract/i,
    });
    expect(region).toHaveTextContent('similarity-contract-v1');
    expect(region).toHaveTextContent(
      /heuristic ranks with a chance percentile, not probabilities/i,
    );
  });

  it('shows every dimension with its score, n, coverage and plain-language null percentile', () => {
    render(<DimensionScores contract={contract} />);

    for (const label of [
      'Company identity',
      'Event identity (symbolic family set)',
      'Topical relatedness (raw embedding)',
      'Stance',
      'Negation',
      'Temporal status',
      'Narrative / framing',
    ]) {
      expect(screen.getByText(label)).toBeInTheDocument();
    }

    const companyRow = screen.getByText('Company identity').closest('li')!;
    expect(companyRow).toHaveTextContent('lexical_token_jaccard');
    expect(companyRow).toHaveTextContent('n 12');
    expect(companyRow).toHaveTextContent('coverage 100%');
    // Plain language first, the numeric rank kept alongside it.
    expect(companyRow).toHaveTextContent(/higher than 50% of random pairs/i);
    expect(companyRow).toHaveTextContent(/null percentile 0\.500/i);
    expect(companyRow).toHaveTextContent(/n 8/);
    expect(companyRow).toHaveTextContent('metadata_exact 0.000');
  });

  it('explains a missing percentile instead of showing a fake one', () => {
    render(
      <DimensionScores
        contract={{
          ...contract,
          topical: dim({
            ...contract.topical,
            nullPercentile: null,
            nullN: 1,
          }),
        }}
      />,
    );

    const row = screen.getByText('Topical relatedness (raw embedding)').closest('li')!;
    expect(row).toHaveTextContent(/no chance percentile/i);
    expect(row).not.toHaveTextContent(/higher than/i);
  });

  it('renders every unsupported dimension with its reason instead of omitting it', () => {
    render(<DimensionScores contract={contract} />);

    const unsupported: Array<[string, string]> = [
      [
        'Stance',
        'the production article schema carries no stance field; an embedding cosine cannot measure it',
      ],
      [
        'Negation',
        'the production article schema carries no negation field; an embedding cosine cannot measure it',
      ],
      [
        'Temporal status',
        'the production article schema carries no temporal-status field for a compared pair',
      ],
      [
        'Narrative / framing',
        'no human narrative label exists and no framing view beat symbolic event matching; not shipped without labels',
      ],
    ];
    for (const [label, reason] of unsupported) {
      const row = screen.getByText(label).closest('li')!;
      expect(row).toHaveTextContent('not measured');
      expect(row).toHaveTextContent(reason);
    }
  });

  it('marks a supported but unscored dimension n/a and explains why instead of faking a zero', () => {
    render(<DimensionScores contract={contract} />);

    const eventRow = screen.getByText('Event identity (symbolic family set)').closest('li')!;
    expect(eventRow).toHaveTextContent('n/a');
    expect(eventRow).toHaveTextContent('not scored');
    expect(eventRow).toHaveTextContent('no event family matched');
    // The embedded companion is still reported, separately.
    expect(eventRow).toHaveTextContent('thread_bbm 0.640');
  });
});
