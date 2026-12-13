import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, useLocation, useNavigate } from 'react-router-dom';
import { App } from '../app/App';
import type { Competition, Match, Page, Season, StandingsPage } from '../api/contracts';

const guid = (value: number) => `aaaaaaaa-aaaa-aaaa-aaaa-${String(value).padStart(12, '0')}`;
const competition: Competition = { id: guid(1), name: 'API Premier League', code: 'APL', sportId: guid(90), sportName: 'Football', sportCode: 'FOOTBALL' };
const secondCompetition = { ...competition, id: guid(2), name: 'API Second League', code: 'ASL' };
const season: Season = { id: guid(11), competitionId: competition.id, key: '2026/27', startDate: '2026-08-01', endDate: '2027-05-31' };
const match: Match = { id: guid(41), seasonId: season.id, homeTeam: { id: guid(21), name: 'API Home' }, awayTeam: { id: guid(22), name: 'API Away' }, kickoffUtc: '2026-10-23T18:30:00Z', status: 'Scheduled', matchday: 4, homeGoals: null, awayGoals: null };
const page = <T,>(items: T[], pageNumber = 1, hasNextPage = false): Page<T> => ({ items, page: pageNumber, pageSize: 20, hasNextPage });
const standings = (pageNumber = 1, hasNextPage = false): StandingsPage => ({ ...page([{ position: pageNumber, team: match.homeTeam }], pageNumber, hasNextPage), seasonId: season.id, snapshot: { id: guid(61), providerKey: 'saved-provider', retrievedAtUtc: '2026-10-23T12:00:00Z', tableType: 'TOTAL', scope: 'ALL' } });
type Handler = (url: URL, init?: RequestInit) => unknown | Promise<unknown>;
function mockApi(handler?: Handler) {
  return vi.fn(async (input: string | URL | Request, init?: RequestInit) => {
    const url = new URL(String(input), 'http://localhost');
    let data: unknown;
    if (handler) data = await handler(url, init);
    else if (url.pathname === '/api/competitions') data = page([competition, secondCompetition]);
    else if (url.pathname === `/api/competitions/${competition.id}/seasons`) data = page([season]);
    else if (url.pathname.startsWith('/api/competitions/')) data = page([]);
    else if (url.pathname.endsWith('/standings')) data = standings();
    else if (url.pathname === '/api/matches' && url.searchParams.get('seasonId')) data = page([match]);
    else throw new Error(`Unexpected endpoint: ${url}`);
    return { ok: true, json: async () => data };
  });
}
function HistoryControls() {
  const location = useLocation();
  const navigate = useNavigate();
  return <><output aria-label="Current URL">{location.pathname}{location.search}</output><button onClick={() => navigate(-1)}>Test back</button><button onClick={() => navigate(1)}>Test forward</button></>;
}
function mount(route = '/competitions?source=api', fetcher = mockApi()) {
  vi.stubGlobal('fetch', fetcher);
  const view = render(<MemoryRouter initialEntries={[route]}><App /><HistoryControls /></MemoryRouter>);
  return { ...view, fetcher };
}
beforeEach(() => localStorage.clear());
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); });

describe('Competitions match centre', () => {
  it('keeps fictional competitions isolated from API requests', async () => {
    const { fetcher } = mount('/competitions?source=demo');
    expect(await screen.findByText('Northern Premier League')).toBeInTheDocument();
    expect(fetcher).not.toHaveBeenCalled();
  });

  it('loads one bounded page per resource and leaves absent standings statistics unavailable', async () => {
    const { fetcher } = mount();
    fireEvent.click(await screen.findByRole('button', { name: `Open ${competition.name}` }));
    const ranks = await screen.findByRole('region', { name: 'Standings' });
    expect(await within(ranks).findByText('API Home')).toBeInTheDocument();
    expect(within(ranks).getAllByRole('columnheader')).toHaveLength(10);
    expect(within(ranks).getByRole('columnheader', { name: 'Points' })).toBeInTheDocument();
    expect(within(ranks).getAllByText('Unavailable').length).toBeGreaterThan(0);
    expect(within(ranks).queryByText('23')).not.toBeInTheDocument();
    expect(await screen.findByRole('button', { name: /API Home score unavailable, versus API Away score unavailable/ })).toBeInTheDocument();
    expect(screen.getByLabelText('Current URL')).toHaveTextContent(`competition=${competition.id}`);
    await waitFor(() => expect(screen.getByLabelText('Current URL')).toHaveTextContent(`season=${season.id}`));
    expect(fetcher).toHaveBeenCalledTimes(4);
    for (const [input] of fetcher.mock.calls) {
      const url = new URL(String(input), 'http://localhost');
      expect(url.searchParams.get('pageSize')).toBe('20');
      expect(url.searchParams.has('from')).toBe(false);
      expect(url.searchParams.has('to')).toBe(false);
    }
  });

  it('searches the loaded catalog and saves matches without refetching resources', async () => {
    const { fetcher } = mount();
    fireEvent.click(await screen.findByRole('button', { name: `Open ${competition.name}` }));
    const save = await screen.findByRole('button', { name: 'Save API Home versus API Away' });
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(4));
    fireEvent.change(screen.getByRole('textbox', { name: 'Search competitions' }), { target: { value: 'Second' } });
    expect(screen.queryByRole('button', { name: `Open ${competition.name}` })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: `Open ${secondCompetition.name}` })).toBeInTheDocument();
    fireEvent.click(save);
    expect(screen.getByRole('button', { name: 'Unsave API Home versus API Away' })).toHaveAttribute('aria-pressed', 'true');
    fireEvent.click(within(screen.getByRole('region', { name: 'Season matches' })).getByRole('button', { name: 'Finished' }));
    expect(fetcher).toHaveBeenCalledTimes(4);
    expect(localStorage.getItem('sportstats.favorites.v1')).toContain(match.id);
  });

  it('restores selections through browser back and forward navigation', async () => {
    mount('/competitions?source=demo');
    fireEvent.click(await screen.findByRole('button', { name: 'Open Northern Premier League' }));
    await waitFor(() => expect(screen.getByLabelText('Current URL')).toHaveTextContent('competition='));
    const firstUrl = screen.getByLabelText('Current URL').textContent;
    fireEvent.click(screen.getByRole('button', { name: 'Open Continental Cup' }));
    await waitFor(() => expect(screen.getByLabelText('Current URL').textContent).not.toBe(firstUrl));
    const secondUrl = screen.getByLabelText('Current URL').textContent;
    fireEvent.click(screen.getByRole('button', { name: 'Test back' }));
    await waitFor(() => expect(screen.getByLabelText('Current URL')).toHaveTextContent(firstUrl!));
    expect((screen.getByRole('combobox', { name: 'Season' }) as HTMLSelectElement).value).not.toBe('');
    fireEvent.click(screen.getByRole('button', { name: 'Test forward' }));
    await waitFor(() => expect(screen.getByLabelText('Current URL')).toHaveTextContent(secondUrl!));
  });

  it.each(['competition=not-a-guid', `competition=${competition.id}&season=invalid`, 'cPage=-1', 'mPage=abc'])('rejects invalid route parameters without requesting data: %s', async query => {
    const { fetcher } = mount(`/competitions?source=api&${query}`);
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(fetcher).not.toHaveBeenCalled();
  });

  it('discards an aborted catalog response after switching to fictional data', async () => {
    let resolve!: (value: ReturnType<typeof page<Competition>>) => void;
    const fetcher = mockApi((_url, init) => new Promise(done => {
      resolve = done;
      expect(init?.signal).toBeDefined();
    }));
    mount('/competitions?source=api', fetcher);
    await waitFor(() => expect(fetcher).toHaveBeenCalledOnce());
    const signal = fetcher.mock.calls[0][1]?.signal;
    fireEvent.change(screen.getByRole('combobox', { name: 'Data source' }), { target: { value: 'demo' } });
    expect(await screen.findByRole('button', { name: 'Open Northern Premier League' })).toBeInTheDocument();
    expect(signal?.aborted).toBe(true);
    await act(async () => { resolve(page([competition])); });
    expect(screen.queryByRole('button', { name: `Open ${competition.name}` })).not.toBeInTheDocument();
  });

  it('paginates all four resources explicitly without exhausting their catalogs', async () => {
    const fetcher = mockApi(url => {
      const number = Number(url.searchParams.get('page') ?? 1);
      if (url.pathname === '/api/competitions') return page([competition], number, number === 1);
      if (url.pathname.endsWith('/seasons')) return page([season], number, number === 1);
      if (url.pathname.endsWith('/standings')) return standings(number, number === 1);
      if (url.pathname === '/api/matches') return page([match], number, number === 1);
      throw new Error(`Unexpected endpoint ${url}`);
    });
    mount('/competitions?source=api', fetcher);
    await screen.findByRole('button', { name: `Open ${competition.name}` });
    expect(fetcher).toHaveBeenCalledOnce();
    fireEvent.click(within(screen.getByRole('navigation', { name: 'Competition pages' })).getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(fetcher.mock.calls.some(([input]) => String(input).includes('/competitions?page=2'))).toBe(true));
    fireEvent.click(await screen.findByRole('button', { name: `Open ${competition.name}` }));
    await screen.findByRole('button', { name: 'Save API Home versus API Away' });
    for (const [navigation, query] of [['Standings pages', 'tPage'], ['Match pages', 'mPage'], ['Season pages', 'sPage']] as const) {
      fireEvent.click(within(screen.getByRole('navigation', { name: navigation })).getByRole('button', { name: 'Next' }));
      await waitFor(() => expect(screen.getByLabelText('Current URL')).toHaveTextContent(`${query}=2`));
      await waitFor(() => expect(within(screen.getByRole('navigation', { name: navigation })).getByRole('button', { name: 'Next' })).toBeDisabled());
    }
    expect(fetcher.mock.calls.every(([input]) => new URL(String(input), 'http://localhost').searchParams.get('pageSize') === '20')).toBe(true);
  });

  it('shows an honest catalog error, retries it, then handles an empty page', async () => {
    const fetcher = mockApi(() => { throw new Error('Offline'); });
    mount('/competitions?source=api', fetcher);
    const catalog = await screen.findByRole('region', { name: 'Competition list' });
    expect(await within(catalog).findByRole('alert')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Open Northern Premier League' })).not.toBeInTheDocument();
    fetcher.mockImplementationOnce(async () => ({ ok: true, json: async () => page([]) }));
    fireEvent.click(within(catalog).getByRole('button', { name: /try again|retry/i }));
    await waitFor(() => expect(within(catalog).queryByRole('alert')).not.toBeInTheDocument());
    await waitFor(() => expect(catalog).toHaveFocus());
    expect(fetcher).toHaveBeenCalledTimes(2);
    expect(within(catalog).queryByRole('button', { name: /Open / })).not.toBeInTheDocument();
  });

  it('ignores a late match response after the selected season changes', async () => {
    const nextSeason = { ...season, id: guid(12), key: '2027/28' };
    let resolveOld!: (data: Page<Match>) => void;
    let oldSignal: AbortSignal | undefined;
    const fetcher = mockApi((url, init) => {
      if (url.pathname === '/api/competitions') return page([competition]);
      if (url.pathname.endsWith('/seasons')) return page([season, nextSeason]);
      if (url.pathname.endsWith('/standings')) return { ...standings(), seasonId: url.pathname.includes(nextSeason.id) ? nextSeason.id : season.id };
      if (url.searchParams.get('seasonId') === season.id) {
        oldSignal = init?.signal as AbortSignal;
        return new Promise<Page<Match>>(resolve => { resolveOld = resolve; });
      }
      return page([{ ...match, id: guid(42), seasonId: nextSeason.id, homeTeam: { ...match.homeTeam, name: 'API New Home' } }]);
    });
    mount(`/competitions?source=api&competition=${competition.id}&season=${season.id}`, fetcher);
    await waitFor(() => expect(resolveOld).toBeDefined());
    fireEvent.change(screen.getByRole('combobox', { name: 'Season' }), { target: { value: nextSeason.id } });
    expect(await screen.findByRole('button', { name: 'Save API New Home versus API Away' })).toBeInTheDocument();
    expect(oldSignal?.aborted).toBe(true);
    await act(async () => { resolveOld(page([match])); });
    expect(screen.queryByRole('button', { name: 'Save API Home versus API Away' })).not.toBeInTheDocument();
    expect(screen.getByLabelText('Current URL')).toHaveTextContent(`season=${nextSeason.id}`);
  });

  it.each(['Seasons', 'Standings', 'Season matches'])('retries an isolated %s failure without replacing API records with demo data', async regionName => {
    let fail = true;
    const fetcher = mockApi(url => {
      if (url.pathname === '/api/competitions') return page([competition]);
      if (url.pathname.endsWith('/seasons')) {
        if (regionName === 'Seasons' && fail) throw new Error('Offline seasons');
        return page([season]);
      }
      if (url.pathname.endsWith('/standings')) {
        if (regionName === 'Standings' && fail) throw new Error('Offline standings');
        return standings();
      }
      if (regionName === 'Season matches' && fail) throw new Error('Offline matches');
      return page([match]);
    });
    mount(`/competitions?source=api&competition=${competition.id}&season=${season.id}`, fetcher);
    const region = await screen.findByRole('region', { name: regionName });
    expect(await within(region).findByRole('alert')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: `Open ${competition.name}` })).toBeInTheDocument();
    fail = false;
    fireEvent.click(within(region).getByRole('button', { name: 'Try again' }));
    await waitFor(() => expect(within(region).queryByRole('alert')).not.toBeInTheDocument());
    await waitFor(() => expect(region).toHaveFocus());
    if (regionName === 'Seasons') expect(await screen.findByRole('combobox', { name: 'Season' })).toHaveValue(season.id);
    else if (regionName === 'Standings') expect(await within(region).findByText('API Home')).toBeInTheDocument();
    else expect(await within(region).findByRole('button', { name: 'Save API Home versus API Away' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Open Northern Premier League' })).not.toBeInTheDocument();
  });

  it('does not request child resources for a season that is absent from the loaded season page', async () => {
    const { fetcher } = mount(`/competitions?source=api&competition=${competition.id}&season=${guid(99)}`);
    expect(await screen.findByText('Selected season is not on the loaded page')).toBeInTheDocument();
    expect(fetcher).toHaveBeenCalledTimes(2);
    expect(screen.queryByRole('region', { name: 'Standings' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Choose first loaded season' }));
    expect(await screen.findByRole('button', { name: 'Save API Home versus API Away' })).toBeInTheDocument();
    expect(fetcher).toHaveBeenCalledTimes(4);
    await waitFor(() => expect(screen.getByRole('region', { name: 'Seasons' })).toHaveFocus());
  });

  it('requests UTC date bounds only when enabled and restores all-date season coverage', async () => {
    const { fetcher } = mount(`/competitions?source=api&competition=${competition.id}&season=${season.id}`);
    await screen.findByRole('button', { name: 'Save API Home versus API Away' });
    const fixtures = screen.getByRole('region', { name: 'Season matches' });
    fireEvent.click(within(fixtures).getByRole('button', { name: 'Filter by date' }));
    expect(within(fixtures).getByLabelText('Match date')).toHaveFocus();
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(5));
    fireEvent.change(within(fixtures).getByLabelText('Match date'), { target: { value: '2028-02-29' } });
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(6));
    const filteredUrl = new URL(String(fetcher.mock.calls[5][0]), 'http://localhost');
    expect(filteredUrl.searchParams.get('seasonId')).toBe(season.id);
    expect(filteredUrl.searchParams.get('from')).toBe('2028-02-29');
    expect(filteredUrl.searchParams.get('to')).toBe('2028-03-01');
    fireEvent.click(within(fixtures).getByRole('button', { name: 'All dates' }));
    expect(within(fixtures).getByRole('button', { name: 'Filter by date' })).toHaveFocus();
    await waitFor(() => expect(fetcher).toHaveBeenCalledTimes(7));
    expect(new URL(String(fetcher.mock.calls[6][0]), 'http://localhost').searchParams.has('from')).toBe(false);
    expect(screen.getByLabelText('Current URL').textContent).not.toContain('date=');
  });

  it('filters status on the currently loaded second match page without refetching or resetting it', async () => {
    const { fetcher } = mount(`/competitions?source=api&competition=${competition.id}&season=${season.id}&mPage=2`);
    await screen.findByRole('button', { name: 'Save API Home versus API Away' });
    const fixtures = screen.getByRole('region', { name: 'Season matches' });
    fireEvent.click(within(fixtures).getByRole('button', { name: 'Finished' }));
    expect(await within(fixtures).findByText('No season matches on this page')).toBeInTheDocument();
    expect(screen.getByLabelText('Current URL')).toHaveTextContent('mPage=2');
    expect(fetcher).toHaveBeenCalledTimes(4);
    fireEvent.click(within(fixtures).getByRole('button', { name: 'All matches' }));
    expect(await within(fixtures).findByRole('button', { name: 'Save API Home versus API Away' })).toBeInTheDocument();
    expect(fetcher).toHaveBeenCalledTimes(4);
  });

  it.each(['Seasons', 'Standings', 'Season matches'])('renders an empty %s page without fabricated records', async regionName => {
    const fetcher = mockApi(url => {
      if (url.pathname === '/api/competitions') return page([competition]);
      if (url.pathname.endsWith('/seasons')) return page(regionName === 'Seasons' ? [] : [season]);
      if (url.pathname.endsWith('/standings')) return regionName === 'Standings' ? { ...standings(), items: [], snapshot: null } : standings();
      return page(regionName === 'Season matches' ? [] : [match]);
    });
    mount(`/competitions?source=api&competition=${competition.id}&season=${season.id}`, fetcher);
    const region = await screen.findByRole('region', { name: regionName });
    expect(await within(region).findByText(new RegExp(`No ${regionName.toLowerCase()} on this page`, 'i'))).toBeInTheDocument();
    expect(within(region).queryByRole('table')).not.toBeInTheDocument();
    expect(within(region).queryByRole('button', { name: 'Save API Home versus API Away' })).not.toBeInTheDocument();
  });
});
