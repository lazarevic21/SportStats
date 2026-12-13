import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api } from '../api/client';
import type { Competition, Match, Page, Season, StandingsPage } from '../api/contracts';
import { DatePicker } from '../components/DatePicker';
import { MatchCard } from '../components/MatchCard';
import { StandingsTable } from '../components/StandingsTable';
import { Badge, EmptyState, Icon, Pagination, Skeleton } from '../components/ui';
import { DEMO_DATE, demoCompetitions, demoMatches, demoSeasons, demoStandings } from '../data/demo';
import { COMPETITION_PAGE_SIZE, competitionQueryKeys, fixtureStatuses, readCompetitionQuery, shiftCompetitionDate, validCompetitionDate } from './competitionQuery';
import { useCompetitionResource } from './useCompetitionResource';
import './competitions.css';

type Props = {
  mode: 'demo' | 'api';
  search: string;
  saved: string[];
  onToggleFavorite: (id: string) => void;
  today: string;
};
type PageKey = 'cPage' | 'sPage' | 'tPage' | 'mPage';
type FocusTarget = 'detail' | 'directory' | 'seasons' | 'standings' | 'matches' | 'date-input' | 'date-enable';

function demoPage<T>(items: T[], page: number): Page<T> {
  const start = (page - 1) * COMPETITION_PAGE_SIZE;
  return { items: items.slice(start, start + COMPETITION_PAGE_SIZE), page, pageSize: COMPETITION_PAGE_SIZE, hasNextPage: start + COMPETITION_PAGE_SIZE < items.length };
}

function ResourceError({ title, onRetry }: { title: string; onRetry: () => void }) {
  return <div role="alert"><EmptyState title={title} action={<button className="button" onClick={onRetry}>Try again</button>}>Saved API records could not be loaded. Other sections remain available; no fictional data has been substituted.</EmptyState></div>;
}

function Pager({ label, page, hasNext, onChange }: { label: string; page: number; hasNext: boolean; onChange: (page: number) => void }) {
  if (page === 1 && !hasNext) return null;
  return <nav aria-label={label}><Pagination page={page} hasNext={hasNext} onChange={onChange}/></nav>;
}

function fullDate(value: string | null) {
  if (!value) return 'Unavailable';
  const parsed = new Date(value);
  return Number.isFinite(parsed.valueOf()) ? parsed.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }) : 'Unavailable';
}

function timestamp(value: string) {
  const parsed = new Date(value);
  return Number.isFinite(parsed.valueOf()) ? `${parsed.toLocaleString('en-GB', { timeZone: 'UTC' })} UTC` : 'Unavailable';
}

export function CompetitionsPage({ mode, search, saved, onToggleFavorite, today }: Props) {
  const [params, setParams] = useSearchParams();
  const directoryRef = useRef<HTMLElement>(null);
  const detailRef = useRef<HTMLElement>(null);
  const seasonsRef = useRef<HTMLElement>(null);
  const standingsRef = useRef<HTMLElement>(null);
  const matchesRef = useRef<HTMLElement>(null);
  const [focusRequest, setFocusRequest] = useState<{ target: FocusTarget; id: number } | null>(null);
  const completedFocus = useRef(0);
  const query = useMemo(() => readCompetitionQuery(params), [params]);
  const { competition: competitionId, season: requestedSeasonId, cPage, sPage, tPage, mPage, date, status } = query;
  const valid = query.errors.length === 0;
  const demoCompetition = demoCompetitions.find(item => item.id.toLowerCase() === competitionId);
  const selectedDemoKnown = mode !== 'demo' || !competitionId || !!demoCompetition;

  const loadCompetitions = useCallback((signal: AbortSignal) => api.competitions({ page: cPage, pageSize: COMPETITION_PAGE_SIZE }, signal), [cPage]);
  const competitionResource = useCompetitionResource<Page<Competition>>(`${mode}:competitions:${cPage}`, mode === 'api' && valid, loadCompetitions);
  const competitionData = mode === 'demo' && valid ? demoPage(demoCompetitions, cPage) : competitionResource.data;
  const selectedCompetition = competitionData?.items.find(item => item.id.toLowerCase() === competitionId);

  const loadSeasons = useCallback((signal: AbortSignal) => api.seasons(competitionId, { page: sPage, pageSize: COMPETITION_PAGE_SIZE }, signal), [competitionId, sPage]);
  const seasonResource = useCompetitionResource<Page<Season>>(`${mode}:seasons:${competitionId}:${sPage}`, mode === 'api' && valid && !!competitionId, loadSeasons);
  const seasonData = mode === 'demo' && valid && competitionId && selectedDemoKnown
    ? demoPage(demoSeasons.filter(item => item.competitionId.toLowerCase() === competitionId), sPage)
    : seasonResource.data;
  // Membership must be verified on the loaded season page; never guess a cross-competition season.
  const { seasons, selectedSeason, seasonId, firstSeasonId } = useMemo(() => {
    const seasons = seasonData?.items.filter(item => item.competitionId.toLowerCase() === competitionId) ?? [];
    const selectedSeason = requestedSeasonId ? seasons.find(item => item.id.toLowerCase() === requestedSeasonId) : seasons[0];
    return { seasons, selectedSeason, seasonId: selectedSeason?.id ?? '', firstSeasonId: !requestedSeasonId ? seasons[0]?.id : undefined };
  }, [seasonData, competitionId, requestedSeasonId]);

  useEffect(() => {
    if (!valid || !firstSeasonId || !competitionId) return;
    setParams(current => {
      // A response must not write its old selection over a newer navigation.
      const currentQuery = readCompetitionQuery(current);
      if (currentQuery.errors.length || currentQuery.competition !== competitionId || currentQuery.sPage !== sPage || current.has('season') || (current.has('source') && current.get('source') !== mode)) return current;
      const next = new URLSearchParams(current);
      next.set('source', mode);
      next.set('season', firstSeasonId);
      return next;
    }, { replace: true });
  }, [valid, firstSeasonId, competitionId, sPage, mode, setParams]);

  const loadStandings = useCallback((signal: AbortSignal) => api.standings(seasonId, { page: tPage, pageSize: COMPETITION_PAGE_SIZE }, signal), [seasonId, tPage]);
  const standingsResource = useCompetitionResource<StandingsPage>(`${mode}:standings:${competitionId}:${seasonId}:${tPage}`, mode === 'api' && valid && !!seasonId, loadStandings);
  const demoStandingsItems = seasonId === demoStandings.seasonId ? demoStandings.items : [];
  const standingsData: StandingsPage | undefined = mode === 'demo' && valid && seasonId
    ? { ...demoPage(demoStandingsItems, tPage), seasonId, snapshot: seasonId === demoStandings.seasonId ? demoStandings.snapshot : null }
    : standingsResource.data;
  const standingsMatchSelection = !standingsData || standingsData.seasonId.toLowerCase() === seasonId.toLowerCase();

  const loadMatches = useCallback((signal: AbortSignal) => api.matches({ seasonId, page: mPage, pageSize: COMPETITION_PAGE_SIZE, ...(date ? { from: date, to: shiftCompetitionDate(date, 1) } : {}) }, signal), [seasonId, mPage, date]);
  const matchesResource = useCompetitionResource<Page<Match>>(`${mode}:matches:${competitionId}:${seasonId}:${mPage}:${date}`, mode === 'api' && valid && !!seasonId, loadMatches);
  const matchData = mode === 'demo' && valid && seasonId
    ? demoPage(demoMatches.filter(item => item.seasonId === seasonId && (!date || item.kickoffUtc?.startsWith(date))), mPage)
    : matchesResource.data;
  const visibleMatches = (matchData?.items ?? []).filter(item => item.seasonId.toLowerCase() === seasonId.toLowerCase() && (status === 'All matches' || item.status === status));
  const matchGroups = new Map<string, Match[]>();
  for (const match of visibleMatches) {
    const parsed = match.kickoffUtc ? new Date(match.kickoffUtc) : undefined;
    const group = parsed && Number.isFinite(parsed.valueOf()) ? parsed.toISOString().slice(0, 10) : '';
    matchGroups.set(group, [...(matchGroups.get(group) ?? []), match]);
  }
  const competitionSearch = search.trim().toLowerCase();
  const visibleCompetitions = (competitionData?.items ?? []).filter(item => `${item.name} ${item.code} ${item.sportName}`.toLowerCase().includes(competitionSearch));

  useEffect(() => {
    if (!focusRequest || focusRequest.id === completedFocus.current) return;
    const { target } = focusRequest;
    const pending = target === 'directory' ? competitionResource.loading
      : target === 'detail' || target === 'seasons' ? seasonResource.loading
      : target === 'standings' ? standingsResource.loading
      : target === 'matches' ? matchesResource.loading : false;
    if (pending) return;
    const element = target === 'detail' ? detailRef.current
      : target === 'directory' ? directoryRef.current
      : target === 'seasons' ? seasonsRef.current
      : target === 'standings' ? standingsRef.current
      : target === 'date-input' ? matchesRef.current?.querySelector<HTMLInputElement>('input[type=date]')
      : target === 'date-enable' ? matchesRef.current?.querySelector<HTMLButtonElement>('[data-filter-date]')
      : matchesRef.current;
    if (!element) return;
    completedFocus.current = focusRequest.id;
    element.focus({ preventScroll: true });
    element.scrollIntoView?.({ block: target === 'date-input' || target === 'date-enable' ? 'nearest' : 'start' });
  }, [focusRequest, competitionResource.loading, seasonResource.loading, standingsResource.loading, matchesResource.loading]);

  function requestFocus(target: FocusTarget) {
    setFocusRequest(previous => ({ target, id: (previous?.id ?? 0) + 1 }));
  }

  function update(values: Record<string, string | null>, replace = false) {
    setParams(current => {
      const next = new URLSearchParams(current);
      for (const [key, value] of Object.entries(values)) {
        if (value === null) next.delete(key);
        else next.set(key, value);
      }
      next.set('source', mode);
      return next;
    }, { replace });
  }
  function selectCompetition(id: string) {
    requestFocus('detail');
    update({ competition: id, season: null, sPage: null, tPage: null, mPage: null, date: null, status: null });
  }
  function selectSeason(id: string) {
    update({ season: id || null, tPage: null, mPage: null, date: null, status: null });
  }
  function changePage(key: PageKey, value: number) {
    requestFocus(key === 'cPage' ? 'directory' : key === 'sPage' ? 'seasons' : key === 'tPage' ? 'standings' : 'matches');
    update({ [key]: value === 1 ? null : String(value), ...(key === 'sPage' ? { season: null, tPage: null, mPage: null, date: null, status: null } : {}) });
  }
  function changeDate(value: string) {
    if (validCompetitionDate(value)) update({ date: value, mPage: null });
  }
  function resetSelection() {
    requestFocus('directory');
    const reset: Record<string, null> = {};
    for (const key of competitionQueryKeys) reset[key] = null;
    update(reset, true);
  }

  if (!valid) return <section className="competitions-notice" aria-label="Invalid competition selection" role="alert"><h2>Check your competition selection</h2><ul>{query.errors.map(error => <li key={error}>{error}</li>)}</ul><p>No API requests are made for an invalid selection.</p><button className="button" onClick={resetSelection}>Reset competition selection</button></section>;

  return <div className="competitions-page">
    <div className="competitions-layout">
      <section className="competition-directory" aria-label="Competition list" tabIndex={-1} ref={directoryRef}>
        <div className="competition-section-heading"><h2>Competition list</h2><Icon name="competitions" size={18}/></div>
        <p className="competition-help">{mode === 'demo' ? 'Fictional competitions.' : 'Saved API competitions.'} Search filters this loaded page only.</p>
        {competitionResource.loading ? <Skeleton/> : competitionResource.error ? <ResourceError title="Competitions are unavailable" onRetry={() => { requestFocus('directory'); competitionResource.retry(); }}/> : <>
          <p className="competition-result-count" role="status">{visibleCompetitions.length} competitions shown on this page</p>
          {visibleCompetitions.length ? <ul className="competition-list">{visibleCompetitions.map(item => <li key={item.id}><button className={`competition-filter competition-option ${item.id.toLowerCase() === competitionId ? 'selected' : ''}`} aria-label={`Open ${item.name}`} aria-pressed={item.id.toLowerCase() === competitionId} onClick={() => selectCompetition(item.id)}><span className="league-code">{item.code}</span><span className="competition-option-label"><strong>{item.name}</strong><small>{item.sportName}</small></span><Icon name="chevron-right" size={16}/></button></li>)}</ul> : <EmptyState title="No competitions on this page">{search ? 'Try a different competition search. Search does not load other pages.' : 'No records were returned for this page. Use Previous when available.'}</EmptyState>}
          {competitionData && <Pager label="Competition pages" page={cPage} hasNext={competitionData.hasNextPage} onChange={value => changePage('cPage', value)}/>}
        </>}
      </section>
      <div className="competition-details">
        {!competitionId ? <section className="competition-panel"><EmptyState title="Choose a competition">Open a competition to browse its seasons, saved standings and fixtures.</EmptyState></section> : !selectedDemoKnown ? <section className="competitions-notice" role="alert"><h2>Competition unavailable in this demo</h2><p>This identifier is not part of the fictional demo. Choose a listed competition.</p><button className="button subtle" onClick={resetSelection}>Back to competition list</button></section> : <>
          <header className="competition-identity" tabIndex={-1} ref={detailRef}><span className="competition-emblem"><Icon name="competitions" size={22}/></span><div><h2>{selectedCompetition?.name ?? 'Selected competition'}</h2><p>{selectedCompetition ? `${selectedCompetition.sportName} · ${selectedCompetition.code}` : `Identifier: ${competitionId}`}</p>{!selectedCompetition && <p>Name is unavailable on the loaded competition page.</p>}</div><Badge>{mode === 'demo' ? 'DEMO' : 'API'}</Badge></header>
          <section className="competition-panel" aria-label="Seasons" tabIndex={-1} ref={seasonsRef}>
            <div className="competition-section-heading"><h2>Seasons</h2><span>Loaded page only</span></div>
            {seasonResource.loading ? <Skeleton/> : seasonResource.error ? <ResourceError title="Seasons are unavailable" onRetry={() => { requestFocus('seasons'); seasonResource.retry(); }}/> : <>
              {seasons.length ? <div className="season-controls"><label htmlFor="competition-season">Season</label><select id="competition-season" aria-label="Season" value={requestedSeasonId || seasonId} onChange={event => selectSeason(event.target.value)}>{requestedSeasonId && !selectedSeason && <option value={requestedSeasonId}>Selected season is not on this page</option>}{seasons.map(item => <option key={item.id} value={item.id}>{item.key}</option>)}</select>{selectedSeason && <span>{fullDate(selectedSeason.startDate)} – {fullDate(selectedSeason.endDate)}</span>}</div> : <EmptyState title="No seasons on this page">No seasons were returned for this competition page. Use Previous when available.</EmptyState>}
              {requestedSeasonId && !selectedSeason && <div className="competition-selection-warning" role="status"><h3>Selected season is not on the loaded page</h3><p>Its membership in this competition cannot be verified. Browse season pages or choose a loaded season. Standings and fixtures are not requested until a season is verified.</p><code>{requestedSeasonId}</code>{seasons[0] && <button className="button subtle" onClick={() => { requestFocus('seasons'); selectSeason(seasons[0].id); }}>Choose first loaded season</button>}</div>}
              {seasonData && <Pager label="Season pages" page={sPage} hasNext={seasonData.hasNextPage} onChange={value => changePage('sPage', value)}/>}
            </>}
          </section>
          {selectedSeason && <>
            <section className="competition-panel" aria-label="Standings" tabIndex={-1} ref={standingsRef}>
              <div className="competition-section-heading"><h2>Standings</h2><span>{selectedSeason.key}</span></div>
              <p className="competition-help">{mode === 'demo' ? 'Fictional demo standings. ' : 'Saved standings. '}A dash means unavailable; zero is a recorded value.</p>
              {standingsResource.loading ? <Skeleton/> : standingsResource.error ? <ResourceError title="Standings are unavailable" onRetry={() => { requestFocus('standings'); standingsResource.retry(); }}/> : !standingsMatchSelection ? <div role="alert" className="competition-selection-warning"><h3>Standings do not match this season</h3><p>The returned snapshot could not be associated with the selected season.</p><button className="button" onClick={() => { requestFocus('standings'); standingsResource.retry(); }}>Try again</button></div> : <>
                {standingsData?.snapshot && <p className="standings-provenance">{mode === 'demo' ? 'Fictional snapshot' : 'Saved snapshot'} · {timestamp(standingsData.snapshot.retrievedAtUtc)}<span>{standingsData.snapshot.tableType} · {standingsData.snapshot.scope} · Provider: {standingsData.snapshot.providerKey}</span></p>}
                {mode === 'api' && standingsData?.snapshot && <p className="standings-provenance">Retrieved time is not the provider's update time. Points adjustments, match coverage and freshness are {standingsData.snapshot.pointsAuthority === 'unverified' && standingsData.snapshot.coverage === 'unverified' && standingsData.snapshot.freshness === 'unverified' ? 'unverified' : 'not established by this response'}.</p>}
                {standingsData?.items.length ? <StandingsTable items={standingsData.items} caption={`${mode === 'demo' ? 'Fictional demo' : 'Saved'} standings for ${selectedCompetition?.name ?? competitionId}, season ${selectedSeason.key}, page ${tPage}`}/> : <EmptyState title="No standings on this page">{mode === 'demo' && seasonId !== demoStandings.seasonId ? 'This fictional season has no demo standings. No table has been generated.' : 'No saved standings positions were returned for this season page.'}</EmptyState>}
                {standingsData && <Pager label="Standings pages" page={tPage} hasNext={standingsData.hasNextPage} onChange={value => changePage('tPage', value)}/>}
              </>}
            </section>
            <section className="competition-panel competition-matches" aria-label="Season matches" tabIndex={-1} ref={matchesRef}>
              <div className="competition-section-heading"><h2>Season matches</h2><span>{selectedSeason.key} · UTC</span></div>
              <div className="competition-date-controls">{date ? <><button className="icon-button date-arrow" aria-label="Previous match day" disabled={date === '0001-01-01'} onClick={() => changeDate(shiftCompetitionDate(date, -1))}><Icon name="chevron-left" size={18}/></button><DatePicker date={date} today={today} onChange={changeDate}/><button className="icon-button date-arrow" aria-label="Next match day" disabled={date === '9998-12-31'} onClick={() => changeDate(shiftCompetitionDate(date, 1))}><Icon name="chevron-right" size={18}/></button><button className="button subtle" onClick={() => { requestFocus('date-enable'); update({ date: null, mPage: null }); }}>All dates</button></> : <><span>All dates in this season</span><button className="button subtle" data-filter-date onClick={() => { requestFocus('date-input'); changeDate(mode === 'demo' ? DEMO_DATE : new Date().toISOString().slice(0, 10)); }}>Filter by date</button></>}</div>
              <div className="filter-bar"><div className="status-tabs" role="group" aria-label="Season match status">{fixtureStatuses.map(item => <button key={item} aria-pressed={item === status} className={item === status ? 'active' : ''} onClick={() => update({ status: item === 'All matches' ? null : item })}>{item === 'Live' && <span className="tiny-dot"/>}{item}</button>)}</div></div>
              <p className="competition-result-count" role="status">{matchesResource.loading ? 'Loading season matches…' : `${visibleMatches.length} matches shown on this page`}. Status filters this page only; dates filter the API request.</p>
              {matchesResource.loading ? <Skeleton/> : matchesResource.error ? <ResourceError title="Season matches are unavailable" onRetry={() => { requestFocus('matches'); matchesResource.retry(); }}/> : <>
                {visibleMatches.length ? [...matchGroups.entries()].sort(([left], [right]) => left.localeCompare(right)).map(([day, items]) => <section className="competition-group" key={day || 'undated'}><header><Icon name="calendar" size={16}/><h3>{day ? `${fullDate(`${day}T00:00:00Z`)} · UTC` : 'Date unavailable'}</h3><span>{items.length} matches</span></header>{items.map(match => <MatchCard key={`${mode}:${match.id}`} match={match} saved={saved.includes(match.id)} onToggle={() => onToggleFavorite(match.id)}/>)}</section>) : <EmptyState title="No season matches on this page">Try another status, select All dates or use Previous when available. No live records or results have been invented.</EmptyState>}
                {matchData && <Pager label="Match pages" page={mPage} hasNext={matchData.hasNextPage} onChange={value => changePage('mPage', value)}/>}
              </>}
            </section>
          </>}
        </>}
      </div>
    </div>
  </div>;
}
