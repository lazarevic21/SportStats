import { useId, useRef } from 'react';
import { dateBoxLabel } from '../app/dates';
import { Icon } from './ui';

export function DatePicker({ date, today, onChange }: { date: string; today: string; onChange: (date: string) => void }) {
  const label = dateBoxLabel(date, today);
  const descriptionId = useId();
  const inputId = useId();
  const inputRef = useRef<HTMLInputElement>(null);
  function openCalendar() {
    const input = inputRef.current;
    if (!input) return;
    input.focus();
    try { input.showPicker?.(); } catch { /* Native keyboard editing remains available if the picker cannot open. */ }
  }
  return <div className="date-picker"><button type="button" className="icon-button calendar-button" aria-label="Choose match date" aria-controls={inputId} onClick={openCalendar}><Icon name="calendar" size={18}/></button><span className="date-field">
    <input id={inputId} ref={inputRef} aria-label="Match date" aria-describedby={descriptionId} type="date" min="0001-01-01" max="9998-12-31" value={date} onChange={event => onChange(event.target.value)}/>
    <span className="date-display" aria-hidden="true">{label}</span>
    <span id={descriptionId} className="visually-hidden">{label}. Match dates and times use UTC.</span>
  </span></div>;
}
