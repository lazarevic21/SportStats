import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { DatePicker } from '../components/DatePicker';

afterEach(() => vi.restoreAllMocks());

describe('calendar button and native date editing', () => {
  it('opens the native calendar from its named button without changing the selected date', () => {
    const showPicker = vi.fn();
    const onChange = vi.fn();
    render(<DatePicker date="2026-10-23" today="2026-10-23" onChange={onChange} />);
    const input = screen.getByLabelText('Match date');
    Object.defineProperty(input, 'showPicker', { configurable: true, value: showPicker });
    fireEvent.click(screen.getByRole('button', { name: 'Choose match date' }));
    expect(showPicker).toHaveBeenCalledOnce();
    expect(input).toHaveValue('2026-10-23');
    expect(onChange).not.toHaveBeenCalled();
  });

  it.each(['missing', 'throws'])('keeps native keyboard editing available when showPicker %s', support => {
    const onChange = vi.fn();
    render(<DatePicker date="2026-10-23" today="2026-10-23" onChange={onChange} />);
    const input = screen.getByLabelText('Match date');
    Object.defineProperty(input, 'showPicker', { configurable: true, value: support === 'missing' ? undefined : () => { throw new DOMException('Unavailable', 'NotAllowedError'); } });
    fireEvent.click(screen.getByRole('button', { name: 'Choose match date' }));
    expect(input).toHaveFocus();
    fireEvent.change(input, { target: { value: '2026-10-25' } });
    expect(onChange).toHaveBeenCalledWith('2026-10-25');
  });
});
