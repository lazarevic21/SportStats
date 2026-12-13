import { afterEach, describe, expect, it } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { StandingsTable } from '../components/StandingsTable';
import type { StandingRow } from '../api/contracts';

const base: StandingRow = {
  position: 2, team: { id: 'synthetic-team', name: 'Synthetic Athletic' },
  played: 8, wins: 4, draws: 2, losses: 2, goalsFor: 14, goalsAgainst: 10,
  goalDifference: 4, points: 14, statisticsAvailability: 'available',
  recentForm: { availability: 'unavailable', reason: 'match_coverage_unverified', results: null },
};
const result = (day: number, outcome: string) => ({ matchId: `match-${day}`, kickoffUtc: `2026-10-${String(day).padStart(2, '0')}T18:00:00Z`, result: outcome });
function mount(row: StandingRow = base) {
  return render(<StandingsTable items={[row]} caption="Synthetic league standings" />);
}
function rowCells() {
  const row = screen.getByRole('rowheader', { name: /Synthetic Athletic/ }).closest('tr')!;
  return within(row).getAllByRole('cell');
}
afterEach(() => document.documentElement.removeAttribute('data-theme'));

describe('complete standings table', () => {
  it('shows all ten columns with a table caption and preserves rank and plain team names', () => {
    mount();
    expect(screen.getByRole('table', { name: 'Synthetic league standings' })).toBeInTheDocument();
    expect(screen.getAllByRole('columnheader')).toHaveLength(10);
    expect(screen.getAllByRole('columnheader').map(cell => cell.textContent)).toEqual([
      'Position', 'Team', 'PPlayed', 'WWins', 'DDraws', 'LLosses',
      'DIFFGoal difference', 'GLSGoals for and against', 'PTSPoints', 'Last 5 results',
    ]);
    expect(screen.getByRole('columnheader', { name: 'Goal difference' })).toBeInTheDocument();
    expect(screen.getByRole('columnheader', { name: 'Goals for and against' })).toBeInTheDocument();
    expect(rowCells().map(cell => cell.textContent).slice(0, 8)).toEqual(['2', '8', '4', '2', '2', '+4', '14:10', '14']);
    expect(screen.getByRole('rowheader', { name: /Synthetic Athletic/ })).toHaveTextContent('Synthetic Athletic');
    expect(screen.queryByRole('link')).not.toBeInTheDocument();
  });

  it('keeps null statistics unknown instead of replacing them with zero', () => {
    mount({ ...base, played: null, wins: null, draws: null, losses: null,
      goalsFor: null, goalsAgainst: null, goalDifference: null, points: null,
      statisticsAvailability: 'unavailable' });
    const statistics = rowCells().slice(1, 8);
    expect(statistics).toHaveLength(7);
    for (const cell of statistics) {
      expect(cell).toHaveTextContent('—');
      expect(cell.textContent?.toLowerCase()).toContain('unavailable');
      expect(cell.textContent).not.toContain('0');
    }
  });

  it('renders actual zero values, including zero goal difference and zero points', () => {
    mount({ ...base, played: 0, wins: 0, draws: 0, losses: 0, goalsFor: 0,
      goalsAgainst: 0, goalDifference: 0, points: 0 });
    expect(rowCells().slice(1, 8).map(cell => cell.textContent)).toEqual(['0', '0', '0', '0', '0', '0:0', '0']);
  });

  it('preserves negative goal difference and supplied negative adjusted points', () => {
    mount({ ...base, goalDifference: -4, points: -2 });
    expect(rowCells()[5]).toHaveTextContent('-4');
    expect(rowCells()[7]).toHaveTextContent('-2');
  });

  it.each([
    [7, '+7'], [0, '0'], [-7, '-7'],
    [null, null], [undefined, null], [Number.NaN, null], [Number.POSITIVE_INFINITY, null],
  ])('formats the supplied DIFF independently of goal totals (%s)', (goalDifference, expected) => {
    mount({ ...base, goalDifference });
    const difference = rowCells()[5];
    if (expected === null) expect(difference).toHaveTextContent('Unavailable');
    else expect(difference.textContent).toBe(expected);
    expect(rowCells()[6].textContent).toBe('14:10');
  });

  it('keeps an available DIFF when GLS is unavailable', () => {
    mount({ ...base, goalsFor: null, goalsAgainst: undefined });
    expect(rowCells()[5].textContent).toBe('+4');
    expect(rowCells()[6]).toHaveTextContent('Unavailable');
  });

  it.each([
    [20, 8, '20:8'], [0, 8, '0:8'], [20, 0, '20:0'],
    [null, 8, null], [20, null, null], [undefined, 8, null], [20, undefined, null],
    [Number.NaN, 8, null], [20, Number.POSITIVE_INFINITY, null],
  ])('formats GLS only when both goal totals are available (%s:%s)', (goalsFor, goalsAgainst, expected) => {
    mount({ ...base, goalsFor, goalsAgainst });
    const goals = rowCells()[6];
    if (expected === null) {
      expect(goals).toHaveTextContent('Unavailable');
      expect(goals.textContent).not.toContain(':');
    } else expect(goals.textContent).toBe(expected);
  });

  it('supports legacy rank/team-only responses without fabricating statistics or form', () => {
    mount({ position: base.position, team: base.team });
    for (const cell of rowCells().slice(1, 8)) expect(cell).toHaveTextContent('—');
    expect(rowCells()[8].textContent?.toLowerCase()).toContain('unavailable');
  });

  it('provides an accessible neutral form placeholder when coverage is unavailable', () => {
    const { container } = mount();
    expect(rowCells()[8].textContent?.toLowerCase()).toContain('unavailable');
    expect(container.querySelectorAll('.standings-result')).toHaveLength(0);
  });

  it('shows fewer than five available results oldest to newest without filler results', () => {
    const { container } = mount({ ...base, recentForm: { availability: 'available', reason: '',
      results: [result(23, 'L'), result(11, 'W'), result(17, 'D')] } });
    const indicators = [...container.querySelectorAll<HTMLElement>('.standings-result')];
    expect(indicators).toHaveLength(3);
    expect(indicators.map(item => item.textContent?.charAt(0))).toEqual(['W', 'D', 'L']);
    expect(indicators.map(item => item.getAttribute('aria-label') || item.getAttribute('title')).join(' ')).toMatch(/win/i);
    expect(indicators.map(item => item.getAttribute('aria-label') || item.getAttribute('title')).join(' ')).toMatch(/draw/i);
    expect(indicators.map(item => item.getAttribute('aria-label') || item.getAttribute('title')).join(' ')).toMatch(/loss/i);
  });

  it('selects only the latest five results, then presents them chronologically', () => {
    const { container } = mount({ ...base, recentForm: { availability: 'available', reason: '', results: [
      result(6, 'L'), result(1, 'L'), result(4, 'W'), result(2, 'D'), result(5, 'D'), result(3, 'W'),
    ] } });
    const indicators = [...container.querySelectorAll<HTMLElement>('.standings-result')];
    expect(indicators).toHaveLength(5);
    expect(indicators.map(item => item.textContent?.charAt(0))).toEqual(['D', 'W', 'W', 'D', 'L']);
  });

  it('offers keyboard focus for the scroll region and each result description', () => {
    const { container } = mount({ ...base, recentForm: { availability: 'available', reason: '', results: [result(12, 'W')] } });
    const region = screen.getByRole('region', { name: /standings.*scroll/i });
    expect(region).toHaveAttribute('tabindex', '0');
    region.focus();
    expect(region).toHaveFocus();
    const indicator = container.querySelector<HTMLElement>('.standings-result')!;
    expect(indicator).toHaveAttribute('tabindex', '0');
    indicator.focus();
    expect(indicator).toHaveFocus();
    expect(indicator.getAttribute('aria-label') || indicator.getAttribute('title')).toMatch(/win/i);
  });

  it('opens a descriptive tooltip on focus and dismisses it with Escape', () => {
    mount({ ...base, recentForm: { availability: 'available', reason: '', results: [result(12, 'W')] } });
    const indicator = screen.getByRole('img', { name: /Synthetic Athletic: Win on/ });
    fireEvent.focus(indicator);
    expect(screen.getByRole('tooltip')).toHaveTextContent(/Win on 12 Oct 2026.*oldest to newest/);
    fireEvent.keyDown(indicator, { key: 'Escape' });
    expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
  });

  it('distinguishes an available empty history from unavailable coverage', () => {
    const { container } = mount({ ...base, recentForm: { availability: 'available', reason: '', results: [] } });
    expect(rowCells()[8].textContent).toMatch(/no completed matches/i);
    expect(container.querySelectorAll('.standings-result')).toHaveLength(0);
  });

  it('dismisses a hover tooltip with Escape when the result does not have focus', () => {
    mount({ ...base, recentForm: { availability: 'available', reason: '', results: [result(12, 'W')] } });
    const indicator = screen.getByRole('img', { name: /Synthetic Athletic: Win on/ });
    fireEvent.mouseEnter(indicator);
    expect(screen.getByRole('tooltip')).toBeInTheDocument();
    expect(indicator).not.toHaveFocus();
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
  });

  it('does not convert malformed values or malformed form entries into real results', () => {
    const malformed = { ...base, played: Number.NaN, wins: '0', points: Number.POSITIVE_INFINITY,
      recentForm: { availability: 'available', reason: '', results: [result(12, 'X')] } } as unknown as StandingRow;
    const { container } = mount(malformed);
    for (const index of [1, 2, 7]) expect(rowCells()[index]).toHaveTextContent('—');
    expect(container.querySelectorAll('.standings-result')).toHaveLength(0);
    expect(rowCells()[8].textContent?.toLowerCase()).toContain('unavailable');
  });

  it('rejects form with an invalid date rather than inventing its ordering', () => {
    const { container } = mount({ ...base, recentForm: { availability: 'available', reason: '',
      results: [{ ...result(12, 'W'), kickoffUtc: 'not-a-date' }] } });
    expect(container.querySelectorAll('.standings-result')).toHaveLength(0);
    expect(rowCells()[8].textContent?.toLowerCase()).toContain('unavailable');
  });

  it('labels partial form coverage while retaining only supplied results', () => {
    const { container } = mount({ ...base, recentForm: { availability: 'partial', reason: 'incomplete_coverage', results: [result(12, 'D')] } });
    expect(container.querySelectorAll('.standings-result')).toHaveLength(1);
    expect(rowCells()[8]).toHaveTextContent(/partial history/i);
  });

  it.each(['light', 'dark'])('keeps semantic content and numeric values in the %s theme', theme => {
    document.documentElement.dataset.theme = theme;
    mount();
    expect(document.documentElement).toHaveAttribute('data-theme', theme);
    expect(screen.getAllByRole('columnheader')).toHaveLength(10);
    expect(rowCells()[7]).toHaveTextContent('14');
  });
});
