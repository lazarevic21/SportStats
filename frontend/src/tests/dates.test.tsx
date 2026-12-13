import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { App } from '../app/App';
import { dateBoxLabel, localDateKey, relativeDateLabel, useLocalCalendarDate } from '../app/dates';

afterEach(() => { vi.useRealTimers(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

describe('local calendar date labels', () => {
  it.each([
    ['2026-10-23', '2026-10-23', 'Today'],
    ['2026-11-01', '2026-10-31', 'Tomorrow'],
    ['2027-01-01', '2026-12-31', 'Tomorrow'],
    ['2026-12-31', '2027-01-01', 'Yesterday'],
    ['2028-02-29', '2028-03-01', 'Yesterday'],
    ['2028-03-01', '2028-02-29', 'Tomorrow'],
    ['2026-03-30', '2026-03-29', 'Tomorrow'],
    ['2026-10-24', '2026-10-25', 'Yesterday'],
  ])('labels %s relative to %s as %s', (selected, today, expected) => {
    expect(relativeDateLabel(selected, today)).toBe(expected);
    expect(dateBoxLabel(selected, today, 'en-GB')).toBe(expected);
  });

  it('formats dates outside the adjacent-day window without a timezone date shift', () => {
    expect(relativeDateLabel('2026-10-20', '2026-10-23')).toBeUndefined();
    expect(dateBoxLabel('2026-10-20', '2026-10-23', 'en-GB')).toBe('20/10/2026');
    expect(dateBoxLabel('2026-10-20', '2026-10-23', 'en-US')).toBe('10/20/2026');
  });

  it('uses local calendar fields when UTC belongs to a different day', () => {
    const now = new Date('2026-10-23T23:30:00Z');
    vi.spyOn(now, 'getFullYear').mockReturnValue(2026);
    vi.spyOn(now, 'getMonth').mockReturnValue(9);
    vi.spyOn(now, 'getDate').mockReturnValue(24);
    expect(localDateKey(now)).toBe('2026-10-24');
    expect(now.toISOString().slice(0, 10)).toBe('2026-10-23');
  });

  it('refreshes at local midnight and leaves the selected native date unchanged', () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 9, 23, 23, 59, 59));
    render(<MemoryRouter><App /></MemoryRouter>);
    const input = screen.getByLabelText('Match date');
    expect(input).toHaveValue('2026-10-23');
    expect(screen.getByText('Today', { selector: '.date-display' })).toBeInTheDocument();
    act(() => { vi.advanceTimersByTime(1000); });
    expect(screen.getByText('Yesterday', { selector: '.date-display' })).toBeInTheDocument();
    expect(input).toHaveValue('2026-10-23');
    fireEvent.change(input, { target: { value: '2026-10-25' } });
    expect(screen.getByText('Tomorrow', { selector: '.date-display' })).toBeInTheDocument();
    expect(input).toHaveValue('2026-10-25');
  });

  it('refreshes on focus after a suspended tab crosses a local date boundary and cleans up', () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 9, 24, 12));
    function Calendar() { return <output>{useLocalCalendarDate()}</output>; }
    const view = render(<Calendar />);
    expect(screen.getByText('2026-10-24')).toBeInTheDocument();
    vi.setSystemTime(new Date(2026, 9, 25, 12));
    fireEvent.focus(window);
    expect(screen.getByText('2026-10-25')).toBeInTheDocument();
    view.unmount();
    expect(vi.getTimerCount()).toBe(0);
  });
});
