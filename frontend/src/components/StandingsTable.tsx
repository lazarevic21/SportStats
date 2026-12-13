import { useEffect, useId, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import type { StandingRow } from '../api/contracts';
import { Initials } from './ui';

interface StandingsTableProps { items: StandingRow[]; caption: string }

const statistics = [
  ['played', 'P', 'Played'], ['wins', 'W', 'Wins'], ['draws', 'D', 'Draws'],
  ['losses', 'L', 'Losses'], ['goalDifference', 'DIFF', 'Goal difference'],
  ['goals', 'GLS', 'Goals for and against'],
  ['points', 'PTS', 'Points'],
] as const;
const formDateFormatter = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC',
});

function Unknown({ label = 'Unavailable' }: { label?: string }) {
  return <span className="standings-unavailable"><span aria-hidden="true">—</span><span className="visually-hidden">{label}</span></span>;
}

function isStatistic(value: number | null | undefined): value is number {
  return typeof value === 'number' && Number.isFinite(value) && Number.isInteger(value);
}

function Statistic({ value, signed = false }: { value: number | null | undefined; signed?: boolean }) {
  if (!isStatistic(value)) return <Unknown/>;
  return <>{signed && value > 0 ? '+' : ''}{value}</>;
}

function Goals({ row }: { row: StandingRow }) {
  if (!isStatistic(row.goalsFor) || !isStatistic(row.goalsAgainst)) return <Unknown/>;
  return <>{row.goalsFor}:{row.goalsAgainst}</>;
}

function ResultIndicator({ result, date, teamName, number, total }: {
  result: 'W' | 'D' | 'L'; date: string; teamName: string; number: number; total: number;
}) {
  const tooltipId = useId();
  const [tooltip, setTooltip] = useState<{ top: number; left: number; width: number } | null>(null);
  const hideTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const anchor = useRef<HTMLSpanElement>(null);
  const outcome = { W: 'Win', D: 'Draw', L: 'Loss' }[result];
  const readableDate = formDateFormatter.format(new Date(date));
  const description = `${teamName}: ${outcome} on ${readableDate} (UTC). Result ${number} of ${total}, oldest to newest.`;
  const tone = { W: 'win', D: 'draw', L: 'loss' }[result];
  const cancelHide = () => { if (hideTimer.current !== null) clearTimeout(hideTimer.current); };
  const show = (element: HTMLElement) => {
    cancelHide();
    const bounds = element.getBoundingClientRect();
    const width = Math.min(280, Math.max(160, window.innerWidth - 24));
    setTooltip({ width, left: Math.max(12, Math.min(bounds.left, window.innerWidth - width - 12)),
      top: Math.max(12, Math.min(bounds.bottom + 8, window.innerHeight - 110)) });
  };
  const scheduleHide = () => { cancelHide(); hideTimer.current = setTimeout(() => setTooltip(null), 180); };
  useEffect(() => () => { if (hideTimer.current !== null) clearTimeout(hideTimer.current); }, []);
  useEffect(() => {
    if (!tooltip) return;
    const hide = () => setTooltip(null);
    const scroll = () => {
      if (document.activeElement !== anchor.current || !anchor.current) { hide(); return; }
      const bounds = anchor.current.getBoundingClientRect();
      setTooltip(current => current ? { ...current,
        left: Math.max(12, Math.min(bounds.left, window.innerWidth - current.width - 12)),
        top: Math.max(12, Math.min(bounds.bottom + 8, window.innerHeight - 110)) } : null);
    };
    const dismiss = (event: KeyboardEvent) => { if (event.key === 'Escape') hide(); };
    window.addEventListener('scroll', scroll, true);
    window.addEventListener('resize', hide);
    window.addEventListener('keydown', dismiss);
    return () => { window.removeEventListener('scroll', scroll, true); window.removeEventListener('resize', hide); window.removeEventListener('keydown', dismiss); };
  }, [tooltip]);

  return <span ref={anchor} className={`standings-result standings-result-${tone}`} tabIndex={0} role="img"
    aria-label={description} aria-describedby={tooltip ? tooltipId : undefined} title={description}
    onFocus={event => show(event.currentTarget)} onBlur={() => { cancelHide(); setTooltip(null); }}
    onMouseEnter={event => show(event.currentTarget)}
    onMouseLeave={event => { if (document.activeElement !== event.currentTarget) scheduleHide(); }}
    onKeyDown={event => { if (event.key === 'Escape') { cancelHide(); setTooltip(null); } }}>
    <span aria-hidden="true">{result}</span>
    {tooltip && createPortal(<span className="standings-result-tooltip standings-result-tooltip-open" id={tooltipId}
      role="tooltip" style={tooltip} onMouseEnter={cancelHide} onMouseLeave={scheduleHide}>{description}</span>, document.body)}
  </span>;
}

function RecentForm({ row }: { row: StandingRow }) {
  const form = row.recentForm;
  if (!form || (form.availability !== 'available' && form.availability !== 'partial') || !Array.isArray(form.results)) {
    return <Unknown label={`Recent form unavailable for ${row.team.name}`}/>;
  }
  const valid = form.results.every(item => item && ['W', 'D', 'L'].includes(item.result)
    && typeof item.kickoffUtc === 'string' && Number.isFinite(Date.parse(item.kickoffUtc)));
  if (!valid) return <Unknown label={`Recent form unavailable for ${row.team.name}`}/>;
  if (!form.results.length) return <Unknown label={form.availability === 'partial'
    ? `Recent form incomplete for ${row.team.name}` : `No completed matches for ${row.team.name}`}/>;

  const results = [...form.results].sort((left, right) => Date.parse(left.kickoffUtc) - Date.parse(right.kickoffUtc)).slice(-5);
  return <div className="standings-form-content">
    {form.availability === 'partial' && <span className="standings-form-partial">Partial history</span>}
    <div className="standings-form" aria-label={`${row.team.name}: last ${results.length} results, oldest to newest${form.availability === 'partial' ? ', incomplete coverage' : ''}`}>
      {results.map((item, index) => <ResultIndicator key={`${item.matchId}:${index}`} result={item.result as 'W' | 'D' | 'L'}
        date={item.kickoffUtc} teamName={row.team.name} number={index + 1} total={results.length}/>)}
    </div>
  </div>;
}

export function StandingsTable({ items, caption }: StandingsTableProps) {
  const scrollHintId = useId();
  return <>
    <p id={scrollHintId} className="standings-scroll-hint">Scroll horizontally for all statistics. Form runs oldest to newest.</p>
    <div className="standings-table-scroll" role="region" aria-label="Standings table, scroll horizontally for all columns"
      aria-describedby={scrollHintId} tabIndex={0}>
      <table className="standings-table">
        <caption className="visually-hidden">{caption}</caption>
        <thead><tr>
          <th scope="col" className="standings-rank">Position</th>
          <th scope="col" className="standings-team-column">Team</th>
          {statistics.map(([key, abbreviation, label]) => <th key={key} scope="col"
            className={`standings-number${key === 'points' ? ' standings-points' : ''}`}>
            <abbr title={label} aria-hidden="true">{abbreviation}</abbr><span className="visually-hidden">{label}</span>
          </th>)}
          <th scope="col" className="standings-form-column">Last 5 results</th>
        </tr></thead>
        <tbody>{items.map((row, index) => <tr key={`${row.team.id}:${index}`}>
          <td className="standings-rank"><Statistic value={row.position}/></td>
          <th scope="row" className="standings-team-column"><span className="standings-team"><Initials name={row.team.name}/><strong>{row.team.name}</strong></span></th>
          {statistics.map(([key]) => <td key={key} className={`standings-number${key === 'points' ? ' standings-points' : ''}`}>
            {key === 'goals' ? <Goals row={row}/> : <Statistic value={row[key]} signed={key === 'goalDifference'}/>}
          </td>)}
          <td className="standings-form-column"><RecentForm row={row}/></td>
        </tr>)}</tbody>
      </table>
    </div>
  </>;
}
