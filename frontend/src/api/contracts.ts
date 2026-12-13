/** Wire contracts mirror the existing read-only API; absence is never a zero. */
export interface Page<T> { items: T[]; page: number; pageSize: number; hasNextPage: boolean }
export interface Pagination { page?: number; pageSize?: number }
export interface Competition { id: string; code: string; name: string; sportId: string; sportCode: string; sportName: string }
export interface Season { id: string; competitionId: string; key: string; startDate: string | null; endDate: string | null }
export interface Team { id: string; name: string; shortName: string | null; crestUrl: string | null }
export interface MatchTeam { id: string; name: string }
export type MatchStatus = 'Unknown' | 'Scheduled' | 'Live' | 'Finished' | 'Postponed' | 'Cancelled' | 'Suspended';
export interface Match { id: string; seasonId: string; homeTeam: MatchTeam; awayTeam: MatchTeam; kickoffUtc: string | null; status: MatchStatus; matchday: number | null; homeGoals: number | null; awayGoals: number | null }
/** UTC date bounds: from inclusive, to exclusive. Competition/status are unsupported. */
export interface MatchQuery extends Pagination { seasonId?: string; teamId?: string; from?: string; to?: string }
export type StandingsAvailability = 'available' | 'partial' | 'unavailable';
export interface StandingsFormResult { matchId: string; kickoffUtc: string; result: string }
export interface StandingsRecentForm { availability: StandingsAvailability; reason: string; results: StandingsFormResult[] | null }
/** New members are optional for older API deployments; null/absence never means zero. */
export interface StandingRow {
  position: number; team: MatchTeam;
  played?: number | null; wins?: number | null; draws?: number | null; losses?: number | null;
  goalsFor?: number | null; goalsAgainst?: number | null; goalDifference?: number | null; points?: number | null;
  statisticsAvailability?: StandingsAvailability; recentForm?: StandingsRecentForm;
}
export interface StandingsSnapshot {
  id: string; providerKey: string; retrievedAtUtc: string; tableType: string; scope: string;
  stage?: string | null; group?: string | null; providerCompetitionId?: string | null;
  providerSeasonId?: string | null; queryYear?: number | null;
  pointsAuthority?: string; coverage?: string; freshness?: string; providerUpdatedAtUtc?: string | null;
}
/** Provider statistics and source metadata; recent form may explicitly be unavailable. */
export interface StandingsPage extends Page<StandingRow> { seasonId: string; snapshot: StandingsSnapshot | null }
