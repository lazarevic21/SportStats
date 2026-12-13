import { lazy, Suspense, useCallback, useEffect, useRef, useState } from 'react';
import { Link, NavLink, useLocation, useSearchParams } from 'react-router-dom';
import { api } from '../api/client';
import type { Match, Page } from '../api/contracts';
import { DEMO_DATE, demoCompetitions, demoMatches, demoSeasons } from '../data/demo';
import { Badge, EmptyState, Future, Icon, Pagination, Skeleton } from '../components/ui';
import { MatchCard } from '../components/MatchCard';
import { ThemeToggle } from '../components/ThemeToggle';
import { readFavorites, writeFavorites } from './favorites';
import { relativeDateLabel, useLocalCalendarDate } from './dates';
import { DatePicker } from '../components/DatePicker';

const navigation = [{ to: '/', name: 'Scores', icon: 'scores' }, { to: '/competitions', name: 'Competitions', icon: 'competitions' }, { to: '/teams', name: 'Teams', icon: 'teams' }, { to: '/saved', name: 'Saved matches', icon: 'star' }];
const CompetitionsPage = lazy(() => import('../pages/CompetitionsPage').then(module => ({ default: module.CompetitionsPage })));
type Result = { key: string; data?: Page<Match>; error?: string };
function shiftDate(date: string, days: number) {
  const value = new Date(`${date}T00:00:00Z`);
  value.setUTCDate(value.getUTCDate() + days);
  return value.toISOString().slice(0, 10);
}

export function App() {
  const location = useLocation();
  const [params, setParams] = useSearchParams();
  const scoresPage = location.pathname === '/' || location.pathname === '/saved';
  const competitionsPage = location.pathname === '/competitions';
  const today = useLocalCalendarDate();
  const previousPath = useRef(location.pathname);
  const mainRef = useRef<HTMLElement>(null);
  const resultsRef = useRef<HTMLDivElement>(null);
  const restoreResultsFocus = useRef(false);
  const [baseMode, setMode] = useState<'demo' | 'api'>(() => params.get('source') === 'api' ? 'api' : 'demo');
  const source = params.get('source');
  const mode = competitionsPage && (source === 'demo' || source === 'api') ? source : baseMode;
  const [date, setDate] = useState(DEMO_DATE);
  const [status, setStatus] = useState('All matches');
  const [search, setSearch] = useState('');
  const [competitionSearch, setCompetitionSearch] = useState('');
  const [competition, setCompetition] = useState('');
  const [saved, setSaved] = useState<string[]>(readFavorites);
  const [page, setPage] = useState(1);
  const [retry, setRetry] = useState(0);
  const [result, setResult] = useState<Result>({ key: '' });
  const key = `${date}:${page}:${retry}`;
  const toggleFavorite = useCallback((id: string) => setSaved(items => items.includes(id) ? items.filter(item => item !== id) : [...items, id]), []);
  useEffect(() => writeFavorites(saved), [saved]);
  useEffect(() => {
    if (restoreResultsFocus.current) {
      resultsRef.current?.focus();
      restoreResultsFocus.current = false;
    }
  }, [saved]);
  useEffect(() => {
    if (previousPath.current !== location.pathname) {
      mainRef.current?.focus();
      previousPath.current = location.pathname;
    }
  }, [location.pathname]);
  useEffect(() => {
    if (mode !== 'api' || !scoresPage) return;
    const controller = new AbortController();
    api.matches({ from: date, to: shiftDate(date, 1), page, pageSize: 20 }, controller.signal)
      .then(data => { if (!controller.signal.aborted) setResult({ key, data }); })
      .catch(() => { if (!controller.signal.aborted) setResult({ key, error: 'The saved-data API could not be reached. Check the API configuration and try again.' }); });
    return () => controller.abort();
  }, [mode, date, page, key, scoresPage]);
  const current = result.key === key ? result : undefined;
  const loading = mode === 'api' && !current;
  const matches = mode === 'demo' ? demoMatches.filter(match => match.kickoffUtc?.startsWith(date)) : current?.data?.items ?? [];
  const filtered = matches.filter(match => (status === 'All matches' || match.status === status)
    && `${match.homeTeam.name} ${match.awayTeam.name}`.toLowerCase().includes(search.toLowerCase())
    && (!competition || mode === 'api' || demoSeasons.find(season => season.id === match.seasonId)?.competitionId === competition)
    && (location.pathname !== '/saved' || saved.includes(match.id)));
  const groups = mode === 'demo' ? demoCompetitions.map(item => ({ title: item.name, subtitle: 'Fictional competition · 2026/27', matches: filtered.filter(match => demoSeasons.find(season => season.id === match.seasonId)?.competitionId === item.id) })).filter(group => group.matches.length) : [{ title: 'Saved API matches', subtitle: 'Results from the current API page', matches: filtered }].filter(group => group.matches.length);
  const dayLabel = relativeDateLabel(date, today) ?? new Date(`${date}T00:00:00Z`).toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'short', timeZone: 'UTC' });
  function changeDate(value: string) {
    const parsed = new Date(value + 'T00:00:00Z');
    if (/^\d{4}-\d{2}-\d{2}$/.test(value) && value >= '0001-01-01' && value <= '9998-12-31' && Number.isFinite(parsed.valueOf()) && parsed.toISOString().slice(0, 10) === value) { setDate(value); setPage(1); }
  }

  return <div className="app-shell">
    <a className="skip-link" href="#main-content">Skip to content</a>
    <header className="topbar">
      <Link to="/" className="brand" aria-label="SportStats home"><span className="brand-mark" aria-hidden="true">S</span><span>Sport<span className="brand-light">Stats</span></span></Link>
      <label className="search-box"><Icon name="search" size={17}/><input aria-label={competitionsPage ? 'Search competitions' : 'Search teams'} placeholder={competitionsPage ? 'Search competitions…' : 'Search teams…'} value={competitionsPage ? competitionSearch : search} onChange={event => competitionsPage ? setCompetitionSearch(event.target.value) : setSearch(event.target.value)}/></label>
      <div className="topbar-actions">
        <Link className="header-saved" to="/saved" aria-label="Favorites — open your shortlist"><Icon name="star" size={18}/><span>Favorites</span><small>{saved.length}</small></Link>
        <label className="mode-control"><span className="visually-hidden">Data source</span><select aria-label="Data source" value={mode} onChange={event => { setMode(event.target.value as 'demo' | 'api'); if (competitionsPage) setParams({ source: event.target.value }); setPage(1); setCompetition(''); setRetry(value => value + 1); }}><option value="demo">Fictional demo</option><option value="api">Saved API data</option></select></label>
        <ThemeToggle/>
      </div>
    </header>
    <nav className="sports-nav" aria-label="Sports"><Link to="/" className="sport-link" aria-current={scoresPage ? 'page' : undefined}><Icon name="ball" size={18}/>Football</Link><span>Scores & statistics <span aria-hidden="true">·</span> UTC</span></nav>
    <div className="workspace">
      <aside className="sidebar" aria-label="SportStats workspace">
        <nav className="primary-nav" aria-label="Main navigation">{navigation.map(item => <NavLink key={item.to} to={item.to === '/competitions' ? `${item.to}?source=${mode}` : item.to} end title={item.name} className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}><span className="nav-icon"><Icon name={item.icon} size={20}/>{item.to === '/saved' && <small>{saved.length}</small>}</span><span>{item.name}</span></NavLink>)}</nav>
        {mode === 'demo' && scoresPage && <section className="sidebar-leagues" aria-labelledby="leagues-heading"><h2 className="nav-label" id="leagues-heading">Demo competitions</h2><button className={`competition-filter ${!competition ? 'selected' : ''}`} aria-pressed={!competition} onClick={() => setCompetition('')}><Icon name="competitions" size={17}/>All competitions <span>{demoCompetitions.length}</span></button>{demoCompetitions.map(item => <button key={item.id} className={`competition-filter ${competition === item.id ? 'selected' : ''}`} aria-pressed={competition === item.id} onClick={() => setCompetition(item.id)}><span className="league-code">{item.code}</span>{item.name}</button>)}</section>}
        {mode === 'api' && <p className="sidebar-note">Saved API records. Browse competitions to choose a season. Match filters apply to the loaded page.</p>}
      </aside>
      <main id="main-content" tabIndex={-1} ref={mainRef}>
        <div className="page-heading"><h1>{location.pathname === '/saved' ? 'Saved matches' : scoresPage ? 'Scores & fixtures' : location.pathname === '/competitions' ? 'Competitions' : location.pathname === '/teams' ? 'Teams' : 'Page not found'}</h1>{!competitionsPage && <span className="edition">{dayLabel}</span>}</div>
        <div className={`source-banner ${mode}`} role="status"><Badge>{mode === 'demo' ? 'DEMO' : 'API'}</Badge><span>{mode === 'demo' ? 'You’re exploring fictional demo data' : 'Saved API data · not a live feed'}</span></div>
        {scoresPage ? <section className="scores-panel" aria-label="Football scores">
          <div className="date-bar"><button className="icon-button date-arrow" aria-label="Previous day" disabled={date === '0001-01-01'} onClick={() => changeDate(shiftDate(date, -1))}><Icon name="chevron-left" size={18}/></button><DatePicker date={date} today={today} onChange={changeDate}/><button className="icon-button date-arrow" aria-label="Next day" disabled={date === '9998-12-31'} onClick={() => changeDate(shiftDate(date, 1))}><Icon name="chevron-right" size={18}/></button><button className="button subtle date-reset" onClick={() => changeDate(mode === 'demo' ? DEMO_DATE : new Date().toISOString().slice(0, 10))}>{mode === 'demo' ? 'Demo day' : 'Today (UTC)'}</button></div>
          <div className="filter-bar"><div className="status-tabs" role="group" aria-label="Match status">{['All matches', 'Live', 'Scheduled', 'Finished'].map(item => <button key={item} aria-pressed={status === item} className={status === item ? 'active' : ''} onClick={() => setStatus(item)}>{item === 'Live' && <span className="tiny-dot"/>}{item}</button>)}</div><span className="utc-label">All times UTC</span></div>
          {mode === 'demo' && <label className="league-select"><span className="visually-hidden">Competition</span><select aria-label="Filter competition" value={competition} onChange={event => setCompetition(event.target.value)}><option value="">All competitions</option>{demoCompetitions.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>}
          <div className="results-caption" role="status" aria-live="polite" tabIndex={-1} ref={resultsRef}>{loading ? 'Loading records…' : `${filtered.length} matches shown`}{mode === 'api' && <span>Search and status filter this page only.</span>}</div>
          {loading ? <Skeleton/> : current?.error && mode === 'api' ? <div role="alert"><EmptyState title="Saved data is unavailable" action={<button className="button" onClick={() => setRetry(value => value + 1)}>Try again</button>}>{current.error}</EmptyState></div> : groups.length ? groups.map(group => <section className="competition-group" key={group.title}><header><Icon name="competitions" size={16}/><div><h2>{group.title}</h2><p>{group.subtitle}</p></div><span>{group.matches.length} matches</span></header>{group.matches.map(match => <MatchCard key={`${mode}:${match.id}`} match={match} saved={saved.includes(match.id)} onToggle={() => { restoreResultsFocus.current = location.pathname === '/saved' && saved.includes(match.id); setSaved(items => items.includes(match.id) ? items.filter(id => id !== match.id) : [...items, match.id]); }}/>)}</section>) : <EmptyState title="No matches to show">{location.pathname === '/saved' ? 'Save a match with the star button. Favorites are stored on this browser when storage is available and still respect your date and filters.' : 'Try another date, team search or match status.'}</EmptyState>}
          {mode === 'api' && current?.data && <Pagination page={page} hasNext={current.data.hasNextPage} onChange={setPage}/>}
          <p className="panel-footnote">{mode === 'demo' ? 'Fictional fixtures. No live data or API requests.' : 'Persisted API records. No live refresh or demo fallback.'} A dash means the score is unavailable.</p>
        </section> : competitionsPage ? <Suspense fallback={<Skeleton/>}><CompetitionsPage mode={mode} search={competitionSearch} saved={saved} onToggleFavorite={toggleFavorite} today={today}/></Suspense> : <section className="scores-panel"><Future title={navigation.find(item => item.to === location.pathname)?.name ? `${navigation.find(item => item.to === location.pathname)?.name} are coming next` : 'This page does not exist'}>This preview focuses on scores and fixtures. Detailed directories and profiles are not implemented yet.</Future><Link className="button back-link" to="/">Back to scores</Link></section>}
      </main>
    </div>
  </div>;
}
