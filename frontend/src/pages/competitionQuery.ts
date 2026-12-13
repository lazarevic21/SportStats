const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const zeroGuid = '00000000-0000-0000-0000-000000000000';
export const COMPETITION_PAGE_SIZE = 20;
export const competitionQueryKeys = ['competition', 'season', 'cPage', 'sPage', 'tPage', 'mPage', 'date', 'status'] as const;
export const fixtureStatuses = ['All matches', 'Live', 'Scheduled', 'Finished'] as const;
export type FixtureStatus = typeof fixtureStatuses[number];

export function validCompetitionDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value < '0001-01-01' || value > '9998-12-31') return false;
  const date = new Date(`${value}T00:00:00Z`);
  return Number.isFinite(date.valueOf()) && date.toISOString().slice(0, 10) === value;
}

export function shiftCompetitionDate(value: string, days: number): string {
  const date = new Date(`${value}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

export function readCompetitionQuery(params: URLSearchParams) {
  const errors: string[] = [];
  for (const key of [...competitionQueryKeys, 'source']) {
    if (params.getAll(key).length > 1) errors.push(`The ${key} selection appears more than once.`);
  }
  const identifier = (name: 'competition' | 'season') => {
    const value = params.get(name);
    if (value === null) return '';
    if (!guid.test(value) || value.toLowerCase() === zeroGuid) errors.push(`The ${name} identifier is invalid. Choose a listed ${name}.`);
    return value.toLowerCase();
  };
  const page = (name: 'cPage' | 'sPage' | 'tPage' | 'mPage') => {
    const value = params.get(name);
    if (value === null) return 1;
    const parsed = Number(value);
    if (!/^[1-9]\d*$/.test(value) || !Number.isSafeInteger(parsed) || (parsed - 1) * COMPETITION_PAGE_SIZE > 2147483647) {
      errors.push(`The ${name} page is invalid. Pages must be positive whole numbers within the supported range.`);
      return 1;
    }
    return parsed;
  };
  const competition = identifier('competition');
  const season = identifier('season');
  const cPage = page('cPage');
  const sPage = page('sPage');
  const tPage = page('tPage');
  const mPage = page('mPage');
  const date = params.get('date') ?? '';
  if (params.has('date') && !validCompetitionDate(date)) errors.push('The match date is invalid. Use a real date between 0001-01-01 and 9998-12-31.');
  const status = params.get('status') ?? 'All matches';
  if (!fixtureStatuses.includes(status as FixtureStatus)) errors.push('The match status is invalid. Choose one of the available status filters.');
  const source = params.get('source');
  if (source !== null && source !== 'demo' && source !== 'api') errors.push('The data source is invalid. Choose fictional demo or saved API data.');
  if (season && !competition) errors.push('Select a competition before selecting a season.');
  return { competition, season, cPage, sPage, tPage, mPage, date, status: status as FixtureStatus, errors };
}
