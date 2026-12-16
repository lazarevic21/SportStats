-- P5-7 trial verification contract (docs/recent-form-priority-5-controlled-capture-plan.md, section 6, checks 1 to 5).
-- Verifies the one batch committed to sportstats_ingest_trial by the P5-6 run of 2026-12-16.
--
-- READ ONLY: one SELECT. It changes nothing and repairs nothing. Run it as sportstats_trial_reader inside
-- BEGIN TRANSACTION READ ONLY ... ROLLBACK, with search_path = pg_catalog, in one psql session:
--     psql -X -q -t -A -F '|' -v ON_ERROR_STOP=1
-- The exact commands are in the P5-7 runbook (same plan). Row 1 fails in any other database, role or transaction mode.
--
-- It reads only tables the reader may SELECT. football.teams, football.matches and the migration history are not among
-- them, so this contract does not check the bootstrap rows of those two football tables directly.
--
-- OUTPUT: check_id|name|status|detail. Counts, IDs, versions and timestamps only: no team name, no score, no provider
-- text. INFO rows are facts to read; they never count as a pass. Row 99 is PASS only if all 19 checks exist and PASS.
--
-- PINNED from the P5-6 run file: the state, batch, idempotency key, request fingerprint and the status counts 150/230.
--
-- Style: ASCII, LF, no BOM, every relation schema-qualified.

WITH
pin AS (SELECT
  '3fbdfb47-3d7b-4939-97c2-1e3f9344defe'::uuid AS state_id,
  'de404943-6c93-47a7-91bf-37f3e2fdbb1a'::uuid AS batch_id,
  'p5-trial-20261216T173102-cde3abed'::text AS idempotency_key,
  '4593d70617d52ccfc0fd25e2be91676d3f6e94c8e1e499bd4d33429e28337a20'::text AS fingerprint,
  150 AS finished, 230 AS timed,
  'p5-trial-1'::text AS policy, 'pl-2026-27-m1'::text AS manifest, 'observation-as-of'::text AS cutoff_meaning,
  'football-data.org'::text AS provider, 'competition:PL'::text AS competition_scope,
  'competition:PL/season:2026'::text AS season_scope),
st AS (SELECT s.* FROM football.season_ingestion_state s JOIN pin p ON s."Id" = p.state_id),
b AS (SELECT x.* FROM football.ingestion_batches x JOIN pin p ON x."Id" = p.batch_id),
cp AS (SELECT c.* FROM football.coverage_checkpoints c JOIN st ON c."Id" = st."CurrentCheckpointId"),
snap AS (SELECT s.* FROM football.standing_snapshots s JOIN cp ON s."Id" = cp."SnapshotId"),
-- Only the versions the checkpoint selects, matched on every identity column.
v AS (
  SELECT v.* FROM cp
  JOIN football.checkpoint_matches m ON m."CheckpointId" = cp."Id" AND m."StateId" = cp."StateId"
    AND m."SeasonId" = cp."SeasonId" AND m."ProviderKey" = cp."ProviderKey"
    AND m."CheckpointGeneration" = 1 AND m."VersionGeneration" = 1
  JOIN football.match_versions v ON v."Id" = m."MatchVersionId" AND v."MatchId" = m."MatchId"
    AND v."StateId" = m."StateId" AND v."SeasonId" = m."SeasonId" AND v."ProviderKey" = m."ProviderKey"
    AND v."HomeTeamId" = m."HomeTeamId" AND v."AwayTeamId" = m."AwayTeamId"
    AND v."IdentityScope" = m."IdentityScope" AND v."ProviderMatchId" = m."ProviderMatchId"
    AND v."Generation" = m."VersionGeneration" AND v."BatchId" = cp."BatchId"),
members AS (SELECT t."TeamId" FROM football.season_teams t JOIN st ON t."SeasonId" = st."SeasonId"),
team_map AS (SELECT e."ExternalId", e."TeamId" FROM football.team_external_ids e JOIN pin p
  ON e."ProviderKey" = p.provider AND e."IdentityScope" = p.competition_scope),
match_map AS (SELECT e."ExternalId", e."MatchId" FROM football.match_external_ids e JOIN pin p
  ON e."ProviderKey" = p.provider AND e."IdentityScope" = p.season_scope),
competition_map AS (SELECT e."ExternalId", e."CompetitionId" FROM platform.competition_external_ids e JOIN pin p
  ON e."ProviderKey" = p.provider AND e."IdentityScope" = p.competition_scope),
season_map AS (SELECT e."ExternalId", e."SeasonId" FROM platform.season_external_ids e JOIN pin p
  ON e."ProviderKey" = p.provider AND e."IdentityScope" = p.season_scope),
-- The retained, sanitized evidence of both captures.
doc AS MATERIALIZED (SELECT b."MatchObservation"::jsonb AS m, b."StandingsObservation"::jsonb AS s FROM b),
ev AS MATERIALIZED (
  SELECT (e.ord - 1)::integer AS idx, e.j -> 'Identity' ->> 'ExternalId' AS match_id,
         e.j -> 'Identity' ->> 'IdentityScope' AS identity_scope,
         e.j -> 'HomeTeam' ->> 'ExternalId' AS home, e.j -> 'AwayTeam' ->> 'ExternalId' AS away,
         e.j -> 'KickoffUtc' ->> 'Value' AS kickoff, e.j -> 'Status' ->> 'Value' AS status,
         e.j -> 'HomeGoals' ->> 'Value' AS home_goals, e.j -> 'AwayGoals' ->> 'Value' AS away_goals,
         e.j -> 'Duration' ->> 'Value' AS duration, e.j -> 'Stage' ->> 'Value' AS stage,
         e.j -> 'Group' ->> 'Value' AS grp,
         ARRAY[e.j -> 'KickoffUtc' ->> 'Presence', e.j -> 'Status' ->> 'Presence', e.j -> 'HomeGoals' ->> 'Presence',
               e.j -> 'AwayGoals' ->> 'Presence', e.j -> 'Duration' ->> 'Presence', e.j -> 'Stage' ->> 'Presence',
               e.j -> 'Group' ->> 'Presence'] AS presence
  FROM doc CROSS JOIN LATERAL jsonb_array_elements(doc.m -> 'Matches') WITH ORDINALITY AS e(j, ord)),
ev_status AS (
  SELECT count(*) AS total, count(*) FILTER (WHERE status = 'SCHEDULED') AS scheduled,
         count(*) FILTER (WHERE status = 'TIMED') AS timed, count(*) FILTER (WHERE status = 'POSTPONED') AS postponed,
         count(*) FILTER (WHERE status = 'FINISHED') AS finished
  FROM ev),
ev_rows AS (
  SELECT r ->> 'ProviderTeamId' AS team, (r ->> 'Position')::integer AS pos, (r ->> 'Played')::integer AS p,
         (r ->> 'Wins')::integer AS w, (r ->> 'Draws')::integer AS d, (r ->> 'Losses')::integer AS l,
         (r ->> 'GoalsFor')::integer AS gf, (r ->> 'GoalsAgainst')::integer AS ga,
         (r ->> 'GoalDifference')::integer AS gd, (r ->> 'Points')::integer AS pts
  FROM doc CROSS JOIN LATERAL jsonb_array_elements(doc.s -> 'Standings' -> 'Rows') AS r),
nodes AS MATERIALIZED (
  SELECT n FROM doc CROSS JOIN LATERAL jsonb_path_query(doc.m, 'strict $.**') AS n
  UNION ALL SELECT n FROM doc CROSS JOIN LATERAL jsonb_path_query(doc.s, 'strict $.**') AS n),
extra_keys AS (
  SELECT DISTINCT k FROM (SELECT n FROM nodes WHERE jsonb_typeof(n) = 'object') o CROSS JOIN LATERAL jsonb_object_keys(o.n) AS k
  WHERE k NOT IN ('Competition', 'QueryYear', 'Source', 'Capture', 'Matches', 'ProviderKey', 'IdentityScope', 'ExternalId',
    'Endpoint', 'RequestStartedAtUtc', 'RetrievedAtUtc', 'ServerDateUtc', 'ProviderObservationId', 'ProviderRevisionId',
    'Identity', 'Season', 'Key', 'StartDate', 'EndDate', 'HomeTeam', 'AwayTeam', 'KickoffUtc', 'Status', 'HomeGoals',
    'AwayGoals', 'Duration', 'Stage', 'Group', 'ProviderUpdatedAtUtc', 'Presence', 'Value', 'HasCompleteFinishedFields',
    'Standings', 'SeasonStart', 'SeasonEnd', 'Rows', 'Position', 'ProviderTeamId', 'Played', 'Wins', 'Draws', 'Losses',
    'GoalsFor', 'GoalsAgainst', 'GoalDifference', 'Points')),
-- Every retained string must be a provider number, a date or time, or one of the fixed words. A name cannot match.
extra_strings AS (
  SELECT n FROM nodes WHERE jsonb_typeof(n) = 'string'
    AND (n #>> '{}') !~ '^([0-9]{1,10}|[0-9]{4}-[0-9]{2}-[0-9]{2}(T[0-9]{2}:[0-9]{2}:[0-9]{2}([.][0-9]{1,7})?Z)?|2026/27)$'
    AND (n #>> '{}') NOT IN ('football-data.org', 'competition:PL', 'competition:PL/season:2026', 'competition-matches-season',
      'FINISHED', 'TIMED', 'SCHEDULED', 'POSTPONED', 'REGULAR', 'REGULAR_SEASON')),
-- Independent recomputation of the table from the finished versions.
perspective AS (
  SELECT "HomeTeamId" AS team, "HomeGoals" AS gf, "AwayGoals" AS ga FROM v WHERE "Status" = 3
  UNION ALL SELECT "AwayTeamId", "AwayGoals", "HomeGoals" FROM v WHERE "Status" = 3),
recomputed AS (
  SELECT t."TeamId" AS team, count(x.team) AS p, count(*) FILTER (WHERE x.gf > x.ga) AS w,
         count(*) FILTER (WHERE x.gf = x.ga) AS d, count(*) FILTER (WHERE x.gf < x.ga) AS l,
         coalesce(sum(x.gf), 0) AS gf, coalesce(sum(x.ga), 0) AS ga
  FROM members t LEFT JOIN perspective x ON x.team = t."TeamId" GROUP BY t."TeamId"),
rows_ AS (SELECT r.* FROM football.standing_rows r JOIN snap ON r."SnapshotId" = snap."Id" AND r."SeasonId" = snap."SeasonId"),
adjusted AS (SELECT "TeamId" FROM rows_ WHERE "Points" IS DISTINCT FROM 3 * "Wins" + "Draws"),
checks(ord, name, ok, detail) AS (
  SELECT 1, 'session_target',
         current_database() = 'sportstats_ingest_trial' AND current_user = 'sportstats_trial_reader'
           AND session_user = 'sportstats_trial_reader' AND current_setting('transaction_read_only') = 'on'
           AND (SELECT NOT r.rolsuper FROM pg_roles r WHERE r.rolname = current_user)
           AND (SELECT shobj_description(d.oid, 'pg_database') FROM pg_database d WHERE d.datname = current_database())
               = 'sportstats-p5-disposable:sportstats_ingest_trial',
         'trial database and marker, sportstats_trial_reader, read-only transaction'
  UNION ALL SELECT 2, 'one_batch',
         (SELECT count(*) FROM football.ingestion_batches) = 1
           AND (SELECT count(*) FROM b JOIN pin p ON b."StateId" = p.state_id AND b."IdempotencyKey" = p.idempotency_key
                 AND b."RequestFingerprint" = p.fingerprint AND b."Outcome" = 1 AND b."BaselineGeneration" = 0
                 AND b."FinalGeneration" = 1) = 1,
         'batches=' || (SELECT count(*) FROM football.ingestion_batches)::text
           || '; the one batch has the state, key and fingerprint of the P5-6 run, Published, generation 0 to 1'
  UNION ALL SELECT 3, 'state_row',
         (SELECT count(*) FROM football.season_ingestion_state) = 1
           AND (SELECT count(*) FROM st JOIN pin p ON st."Generation" = 1 AND st."CurrentCheckpointId" IS NOT NULL
                 AND st."ManifestBaselineId" = st."CurrentCheckpointId" AND st."ProviderKey" = p.provider
                 AND st."TableType" = 'TOTAL' AND st."Scope" = 'REGULAR_SEASON' AND st."Stage" = 'REGULAR_SEASON'
                 AND st."GroupKey" = 'N') = 1,
         'state rows=' || (SELECT count(*) FROM football.season_ingestion_state)::text || ' generation='
           || coalesce((SELECT "Generation"::text FROM st), 'none') || '; current checkpoint set and equal to the manifest baseline'
  UNION ALL SELECT 4, 'one_checkpoint',
         (SELECT count(*) FROM football.coverage_checkpoints) = 1
           AND (SELECT count(*) FROM cp JOIN b ON cp."BatchId" = b."Id" AND cp."StateId" = b."StateId" AND cp."SeasonId" = b."SeasonId"
                 WHERE cp."Generation" = 1 AND cp."MappingGeneration" = 0 AND cp."ExpectedMatchCount" = 380 AND cp."Complete"
                   AND cp."Reconciled" AND coalesce(cp."ManifestBaselineId", cp."Id") = cp."Id"
                   AND cp."InvalidatedAtUtc" IS NULL AND cp."InvalidationReason" IS NULL AND cp."SuccessorId" IS NULL) = 1,
         'checkpoints=' || (SELECT count(*) FROM football.coverage_checkpoints)::text || ' id='
           || coalesce((SELECT "Id"::text FROM cp), 'none') || '; complete, reconciled, not invalidated'
  UNION ALL SELECT 5, 'scope_identities',
         (SELECT count(*) FROM platform.competition_external_ids) = 1 AND (SELECT count(*) FROM platform.season_external_ids) = 1
           AND (SELECT count(*) FROM platform.competitions) = 1 AND (SELECT count(*) FROM platform.seasons) = 1
           AND (SELECT count(*) FROM st JOIN season_map s ON s."SeasonId" = st."SeasonId" AND s."ExternalId" = '2502'
                 JOIN competition_map c ON c."CompetitionId" = st."CompetitionId" AND c."ExternalId" = '2021'
                 JOIN platform.seasons se ON se."Id" = st."SeasonId" AND se."CompetitionId" = st."CompetitionId"
                   AND extract(year FROM se."StartDate") = 2026
                 JOIN platform.competitions co ON co."Id" = st."CompetitionId" AND co."Code" = 'PL'
                 JOIN platform.sports sp ON sp."Id" = co."SportId" AND sp."Code" = 'football') = 1,
         'one competition (2021, PL, football) and one season (2502, starts in 2026), both mapped and used by the state row'
  UNION ALL SELECT 6, 'participants',
         (SELECT count(*) FROM football.season_teams) = 20 AND (SELECT count(*) FROM members) = 20
           AND (SELECT count(*) FROM football.team_external_ids) = 20
           AND (SELECT count(DISTINCT t."TeamId") FROM team_map t JOIN members m ON m."TeamId" = t."TeamId") = 20,
         'season teams=' || (SELECT count(*) FROM members)::text || ' team mappings='
           || (SELECT count(*) FROM football.team_external_ids)::text || '; one mapping per participant'
  UNION ALL SELECT 7, 'fixtures_and_versions',
         (SELECT count(*) FROM football.checkpoint_matches) = 380 AND (SELECT count(*) FROM football.match_versions) = 380
           AND (SELECT count(*) FROM v) = 380 AND (SELECT count(DISTINCT "Id") FROM v) = 380
           AND (SELECT count(DISTINCT "MatchId") FROM v) = 380
           AND (SELECT count(DISTINCT "ObservationIndex") FROM v WHERE "ObservationIndex" BETWEEN 0 AND 379) = 380
           AND NOT EXISTS (SELECT 1 FROM v WHERE "Generation" <> 1 OR "PredecessorId" IS NOT NULL OR "Disposition" <> 0),
         'checkpoint fixtures=' || (SELECT count(*) FROM football.checkpoint_matches)::text || ' versions='
           || (SELECT count(*) FROM football.match_versions)::text || ' selected=' || (SELECT count(*) FROM v)::text
           || '; each fixture selects one version of this batch at generation 1'
  UNION ALL SELECT 8, 'match_mappings',
         (SELECT count(*) FROM football.match_external_ids) = 380
           AND (SELECT count(DISTINCT m."MatchId") FROM match_map m JOIN v ON v."MatchId" = m."MatchId"
                 AND v."ProviderMatchId" = m."ExternalId" JOIN pin p ON v."IdentityScope" = p.season_scope) = 380,
         'match mappings=' || (SELECT count(*) FROM football.match_external_ids)::text || '; each agrees with its version'
  UNION ALL SELECT 9, 'directed_pairs',
         (SELECT count(DISTINCT ("HomeTeamId", "AwayTeamId")) FROM v) = 380
           AND NOT EXISTS (SELECT 1 FROM v WHERE "HomeTeamId" = "AwayTeamId"
                OR "HomeTeamId" NOT IN (SELECT "TeamId" FROM members) OR "AwayTeamId" NOT IN (SELECT "TeamId" FROM members)),
         'distinct home/away pairs=' || (SELECT count(DISTINCT ("HomeTeamId", "AwayTeamId")) FROM v)::text
           || ' of 380; every team is a participant'
  UNION ALL SELECT 10, 'one_snapshot',
         (SELECT count(*) FROM football.standing_snapshots) = 1 AND (SELECT count(*) FROM football.standing_rows) = 20
           AND (SELECT count(*) FROM rows_ r JOIN members m ON m."TeamId" = r."TeamId") = 20
           AND (SELECT count(*) FROM snap JOIN b ON snap."SeasonId" = b."SeasonId" AND snap."ProviderKey" = b."ProviderKey"
                 AND snap."RetrievedAtUtc" = b."StandingsCaptureCompletedAtUtc"
                 WHERE snap."TableType" = 'TOTAL' AND snap."Scope" = 'REGULAR_SEASON' AND snap."Stage" = 'REGULAR_SEASON'
                   AND snap."Group" IS NULL AND snap."ProviderCompetitionId" = '2021' AND snap."ProviderSeasonId" = '2502'
                   AND snap."QueryYear" = 2026) = 1,
         'snapshots=' || (SELECT count(*) FROM football.standing_snapshots)::text || ' rows='
           || (SELECT count(*) FROM football.standing_rows)::text || '; one row per participant, TOTAL table of this capture'
  UNION ALL SELECT 11, 'standings_reconcile',
         (SELECT count(*) FROM rows_ r JOIN recomputed c ON c.team = r."TeamId" AND c.p = r."Played" AND c.w = r."Wins"
            AND c.d = r."Draws" AND c.l = r."Losses" AND c.gf = r."GoalsFor" AND c.ga = r."GoalsAgainst"
            AND c.gf - c.ga = r."GoalDifference") = 20
           AND (SELECT sum(p) FROM recomputed) = 2 * (SELECT finished FROM pin),
         'teams equal=' || (SELECT count(*) FROM rows_ r JOIN recomputed c ON c.team = r."TeamId" AND c.p = r."Played"
            AND c.w = r."Wins" AND c.d = r."Draws" AND c.l = r."Losses" AND c.gf = r."GoalsFor" AND c.ga = r."GoalsAgainst"
            AND c.gf - c.ga = r."GoalDifference")::text || ' of 20 (P W D L GF GA GD recomputed from the finished versions)'
  UNION ALL SELECT 12, 'rows_as_given',
         (SELECT count(*) FROM ev_rows) = 20
           AND (SELECT count(*) FROM ev_rows e JOIN team_map t ON t."ExternalId" = e.team JOIN rows_ r ON r."TeamId" = t."TeamId"
                 AND r."Position" = e.pos AND r."Played" = e.p AND r."Wins" = e.w AND r."Draws" = e.d AND r."Losses" = e.l
                 AND r."GoalsFor" = e.gf AND r."GoalsAgainst" = e.ga AND r."GoalDifference" = e.gd AND r."Points" = e.pts) = 20,
         'stored rows equal the retained standings evidence, points included (never recomputed)'
  UNION ALL SELECT 13, 'status_counts',
         (SELECT s.total = 380 AND s.scheduled + s.timed + s.postponed + s.finished = 380 AND s.finished = p.finished
            AND s.timed = p.timed FROM ev_status s CROSS JOIN pin p),
         (SELECT 'retained evidence: SCHEDULED ' || scheduled || ', TIMED ' || timed || ', POSTPONED ' || postponed
            || ', FINISHED ' || finished || ', total ' || total FROM ev_status)
  UNION ALL SELECT 14, 'kickoffs_and_scores',
         (SELECT count(*) FROM v) = 380 AND (SELECT count(*) FROM ev) = 380
           AND NOT EXISTS (SELECT 1 FROM v WHERE "KickoffUtc" IS NULL
                OR ("Status" IS DISTINCT FROM 3 AND ("HomeGoals" IS NOT NULL OR "AwayGoals" IS NOT NULL)))
           AND NOT EXISTS (SELECT 1 FROM ev WHERE kickoff IS NULL
                OR (status IS DISTINCT FROM 'FINISHED' AND (home_goals IS NOT NULL OR away_goals IS NOT NULL))),
         'without kickoff: versions ' || (SELECT count(*) FROM v WHERE "KickoffUtc" IS NULL)::text || ', evidence '
           || (SELECT count(*) FROM ev WHERE kickoff IS NULL)::text || '; not finished but with a score: versions '
           || (SELECT count(*) FROM v WHERE "Status" IS DISTINCT FROM 3 AND ("HomeGoals" IS NOT NULL OR "AwayGoals" IS NOT NULL))::text
           || ', evidence ' || (SELECT count(*) FROM ev WHERE status IS DISTINCT FROM 'FINISHED'
                                 AND (home_goals IS NOT NULL OR away_goals IS NOT NULL))::text
  UNION ALL SELECT 15, 'versions_equal_evidence',
         (SELECT count(*) FROM v JOIN ev e ON e.idx = v."ObservationIndex" AND e.match_id = v."ProviderMatchId"
            AND e.identity_scope = v."IdentityScope"
            JOIN team_map h ON h."ExternalId" = e.home AND h."TeamId" = v."HomeTeamId"
            JOIN team_map a ON a."ExternalId" = e.away AND a."TeamId" = v."AwayTeamId"
            WHERE e.kickoff::timestamptz IS NOT DISTINCT FROM v."KickoffUtc"
              AND CASE e.status WHEN 'SCHEDULED' THEN 1 WHEN 'TIMED' THEN 1 WHEN 'FINISHED' THEN 3 WHEN 'POSTPONED' THEN 4 END = v."Status"
              AND e.home_goals::integer IS NOT DISTINCT FROM v."HomeGoals" AND e.away_goals::integer IS NOT DISTINCT FROM v."AwayGoals"
              AND e.duration IS NOT DISTINCT FROM v."Duration" AND e.stage IS NOT DISTINCT FROM v."Stage"
              AND e.grp IS NOT DISTINCT FROM v."Group"
              AND e.presence = ARRAY[v."KickoffPresence", v."StatusPresence", v."HomeGoalsPresence", v."AwayGoalsPresence",
                                     v."DurationPresence", v."StagePresence", v."GroupPresence"]::text[]) = 380,
         'every version equals its retained observation: identity, teams, kickoff, status, score, duration, stage, group'
  -- The evidence text has 100 ns digits; the columns hold microseconds. Reading the text rounds, writing the column cuts off.
  UNION ALL SELECT 16, 'capture_times',
         (SELECT b."MatchCaptureStartedAtUtc" - (doc.m -> 'Capture' ->> 'RequestStartedAtUtc')::timestamptz BETWEEN interval '-1 microsecond' AND interval '1 microsecond'
             AND b."MatchCaptureCompletedAtUtc" - (doc.m -> 'Capture' ->> 'RetrievedAtUtc')::timestamptz BETWEEN interval '-1 microsecond' AND interval '1 microsecond'
             AND b."StandingsCaptureStartedAtUtc" - (doc.s -> 'Capture' ->> 'RequestStartedAtUtc')::timestamptz BETWEEN interval '-1 microsecond' AND interval '1 microsecond'
             AND b."StandingsCaptureCompletedAtUtc" - (doc.s -> 'Capture' ->> 'RetrievedAtUtc')::timestamptz BETWEEN interval '-1 microsecond' AND interval '1 microsecond'
             AND b."MatchCaptureStartedAtUtc" <= b."MatchCaptureCompletedAtUtc"
             AND b."StandingsCaptureStartedAtUtc" <= b."StandingsCaptureCompletedAtUtc"
             AND cp."CutoffUtc" = least(b."MatchCaptureCompletedAtUtc", b."StandingsCaptureCompletedAtUtc")
             AND b."VerifiedAtUtc" = cp."VerifiedAtUtc"
             AND cp."VerifiedAtUtc" >= greatest(b."MatchCaptureCompletedAtUtc", b."StandingsCaptureCompletedAtUtc")
             AND cp."ExpiresAtUtc" = cp."VerifiedAtUtc" + interval '24 hours'
           FROM b CROSS JOIN doc CROSS JOIN cp),
         'both capture intervals stored and equal to the evidence; cutoff = earlier completion; window '
           || coalesce((SELECT to_char("VerifiedAtUtc" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"') || ' to '
                         || to_char("ExpiresAtUtc" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"') FROM cp), 'none')
  UNION ALL SELECT 17, 'policy_and_manifest',
         (SELECT b."PolicyVersion" = p.policy AND cp."PolicyVersion" = p.policy AND cp."ManifestVersion" = p.manifest
             AND cp."CutoffMeaning" = p.cutoff_meaning AND b."Profile" = 'PL-2026-TOTAL-1' AND b."ProviderCompetitionId" = '2021' AND b."ProviderSeasonId" = '2502'
           FROM b CROSS JOIN cp CROSS JOIN pin p)
           AND NOT EXISTS (SELECT 1 FROM v CROSS JOIN pin p WHERE v."PolicyVersion" <> p.policy),
         'profile PL-2026-TOTAL-1 on the batch; policy p5-trial-1 on the batch, the checkpoint and every version; manifest pl-2026-27-m1 and observation-as-of on the checkpoint'
  UNION ALL SELECT 18, 'digests_and_encodings',
         (SELECT b."MatchEncoding" = 'source-preserving-matches-v1' AND b."StandingsEncoding" = 'source-preserving-standings-v1'
             AND b."MatchDigest" = encode(sha256(convert_to(b."MatchObservation", 'UTF8')), 'hex')
             AND b."StandingsDigest" = encode(sha256(convert_to(b."StandingsObservation", 'UTF8')), 'hex')
             AND b."MatchProviderRevision" IS NULL AND b."StandingsProviderRevision" IS NULL FROM b),
         'both encodings as expected; both SHA-256 digests recomputed from the stored text and equal'
  UNION ALL SELECT 19, 'retained_content',
         (SELECT count(*) FROM nodes) > 0 AND NOT EXISTS (SELECT 1 FROM extra_keys) AND NOT EXISTS (SELECT 1 FROM extra_strings),
         'unexpected keys=' || (SELECT count(*) FROM extra_keys)::text || ' unexpected strings='
           || (SELECT count(*) FROM extra_strings)::text || ' (no names, URLs, tokens or free text can pass)'),
info(ord, name, detail) AS (
  SELECT 20, 'possible_points_adjustments', (SELECT count(*) FROM adjusted)::text || ' teams with points <> 3W+D'
           || coalesce(': ' || (SELECT string_agg("TeamId"::text, ' ' ORDER BY "TeamId") FROM adjusted), '')
  UNION ALL SELECT 21, 'request_origin', 'stored: endpoint label '
           || coalesce((SELECT CASE WHEN m -> 'Source' ->> 'Endpoint' = 'competition-matches-season'
                THEN 'competition-matches-season' ELSE 'unexpected' END FROM doc), 'none')
           || ', query year ' || coalesce((SELECT (m ->> 'QueryYear') FROM doc), 'none')
           || ', profile ' || coalesce((SELECT CASE WHEN "Profile" = 'PL-2026-TOTAL-1' THEN "Profile" ELSE 'unexpected' END FROM b), 'none')
           || '; the request paths themselves are not stored')
SELECT ord AS check_id, name, CASE WHEN ok IS TRUE THEN 'PASS' ELSE 'FAIL' END AS status, detail FROM checks
UNION ALL SELECT ord, name, 'INFO', detail FROM info
UNION ALL SELECT 99, 'OVERALL',
       CASE WHEN count(*) FILTER (WHERE ok IS TRUE) = 19 AND count(*) = 19 THEN 'PASS' ELSE 'FAIL' END,
       'PASS only if exactly 19 check rows exist and all 19 are PASS' FROM checks
ORDER BY 1;
