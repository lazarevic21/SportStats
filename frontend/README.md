# SportStats frontend

An original React/TypeScript interface for the existing read-only SportStats API.

## Local development

Use Node.js 22.12 or later. Run `npm ci` then `npm run dev` from this directory.
Run `npm run typecheck`, `npm run lint`, `npm run build`, and `npm test` to verify.

From the isolated worktree root, start on a fixed local port with:

```powershell
cd frontend
npm run dev -- --port 5173 --strictPort
```

Open http://127.0.0.1:5173/. Ensure Node.js and npm are available on PATH.

Favorites store only match IDs in this browser's localStorage under
`sportstats.favorites.v1`. Invalid saved values are ignored; when storage is
blocked or full, choices work in memory for the current session. Saved matches
still respect the selected date, source, filters and loaded API page. Favorites
do not synchronize between open tabs. No external fonts or analytics are loaded.

## Interface and themes

The match centre uses the Carbon Orange identity, with compact
scores, a league sidebar, and a focused match list. The header keeps team search,
favorites and theme switching close at hand. Compact sports navigation identifies
the currently supported sport.
Competition filtering remains available at every screen size. Summary cards and
generic contextual panels have been removed to bring fixtures into view sooner.

Carbon Orange uses charcoal surfaces with orange accents. Dark mode defines the
page as `#191B1E`, cards as `#292C30`, raised surfaces and borders as `#40444A`,
the primary accent as `#FF9055`, text as `#F5F5F3` and muted text as `#AEB3BA`.
Light mode pairs white and warm off-white surfaces with a burnt-orange accent.
Semantic tokens cover focus, favorites, live, error and warning states. Loading
placeholders use a solid pulse with reduced-motion support; no gradients are used.

Use the moon/sun button in the header to switch themes. The initial theme uses
the browser's system preference unless a valid explicit choice exists under
`sportstats.theme.v1` in localStorage. Storage errors leave switching usable in
memory. Themes are applied before React renders; preference changes made in
other tabs or system settings are picked up on reload.

Shared CSS custom properties in `src/styles.css` define surfaces, foregrounds,
accents, spacing, radii and motion. Reuse the existing Badge, Icon, EmptyState,
Skeleton, Pagination, MatchCard and ThemeToggle components for future views.
Components share native controls, visible focus states and reduced-motion rules.
Typography uses system fonts and icons use inline SVG; no UI dependency was added.

Alignment rules live in `src/styles.css`: use `--control-size` (36px) for desktop
controls, `--touch-target` (44px) on mobile, `--control-line-height` (1.25),
`--body-line-height` (1.5), and `--icon-gap` (8px). Buttons and icon controls center
their contents with flex or grid, and SVGs render as blocks to avoid text-baseline
offsets. Sidebar links use 14px text, 20px icons and compact 44px minimum rows.
The mobile navigation count stays in grid flow beside its icon rather than using
an absolute badge offset; longer labels can wrap without overlapping.

Use `min-width: 0` and wrapping for flexible text columns; keep icons and scores
in nonshrinking columns and center them against the whole text block. Apply the
same rules to filters, competition headers, match rows and form controls. Use
shared spacing tokens instead of negative margins or positional nudges to fix
alignment. Absolute positioning is reserved for intentional layers such as the
date-label overlay and accessibility helpers, rather than control alignment.

The date arrows and exterior calendar button share the same control dimensions.
The calendar button opens the native date picker when supported, with native input
focus as its fallback. The duplicate native calendar indicator is hidden for every
date. The date field centers its relative label at rest and exposes native date
segments during keyboard editing. On mobile, the reset action moves to a second
grid row so both arrows, calendar button and date field remain usable at 320px.

Hover motion uses `--motion-duration` (180ms), `--motion-easing` (ease-out), and
`--motion-scale` (1.02). Dense match disclosure buttons use the smaller
`--motion-scale-dense` (1.003), keeping their separate favorite buttons clear.
Only individual actions scale; match containers, native inputs and selects do
not. Transforms preserve layout flow, and surrounding padding leaves room for
the effect. Active and saved colors stay distinct during hover.

Hover effects require a hover-capable fine pointer. Reduced-motion preferences
disable scaling and transitions while retaining immediate surface feedback.
Keyboard focus indicators remain visible; focus-visible and disabled controls
do not scale. Reuse these tokens and scoped selectors for future actions rather
than adding shadows, permanent compositor layers, or container-wide transforms.

Verification includes headless Edge in light/dark themes at 1440, 768, 390 and 320px, keyboard disclosure
and skip-link focus, basic accessibility-tree semantics, and mocked API failure
states. Manual screen-reader testing and other browsers remain unverified.

Demo mode uses fictional deterministic fixtures; it does not contact the API.
API mode reads `/api` on the same origin. A separately authorized environment
must serve or proxy those routes to the existing backend. Vite does not start
the backend, configure PostgreSQL, or provide a database connection. API errors
remain errors and never silently substitute demo content.

Match date boundaries use UTC. Missing scores remain unavailable, not zero.
The existing API exposes persisted snapshots, not a guaranteed live feed.
Search and status filters apply to the loaded match page; pagination remains
explicit. Unsupported statistics and future views are labeled as unavailable.

## Competitions standings v2

Open Competitions from the sidebar or `/competitions`. The existing header search
filters competition names, codes and sports on the loaded directory page. Choose
a competition, then a season to view standings and fixtures. Standings show rank,
team, P/W/D/L, GF/GA/GD, points and the last five results when supplied.
The nullable contract follows the isolated `phase/complete-standings` backend;
new fields are optional for compatibility with older deployments. Missing/null
statistics show an accessible dash, while real zero remains zero. Positive goal
difference has a plus sign; provider ranking and points remain unchanged.
Favorites and inline match details reuse the Scores controls and browser storage.

The directory, seasons, standings and fixtures have independent pagination and
loading, empty, error and retry states. API search and status filters apply only
to loaded records because the backend does not support those server filters.
Season fixtures can be viewed across all dates or narrowed to one UTC match date.

Selections and page numbers live in the URL: `source=demo|api`, `competition`,
`season`, `cPage`, `sPage`, `tPage`, and `mPage`, with optional `date` and `status`.
Links can be reloaded and browser back/forward restores those selections. The
first available season on the loaded page is selected when no season is given;
this does not imply it is the newest season. A season outside the loaded season
page must be located with season pagination before its data is displayed.
Switching source clears selections so records from different sources cannot mix.

API mode uses the existing read-only `/api/competitions`,
`/api/competitions/{competitionId}/seasons`, `/api/seasons/{seasonId}/standings`,
and `/api/matches?seasonId=...` endpoints, with page size 20. Demo mode uses only
the existing explicitly fictional fixtures. Only the first demo season has a
standings fixture; other demo standings remain unavailable. Requests are bounded,
cancelled when selections change, and stale responses cannot replace newer data.
The Competitions code and styles load separately from the Scores bundle.

The table scrolls horizontally within its panel and can be focused for keyboard
scrolling. Form indicators use W/D/L letters plus green/gray/red theme tokens,
with keyboard/hover tooltips and Escape dismissal. Available form is limited to
five results, oldest to newest; partial coverage is labeled. Unavailable form
stays unavailable rather than being calculated from paged fixtures. The current
backend reports form unavailable because match coverage remains unverified.
The first demo season includes explicitly fictional statistics and form to
preview this UI; these never fill missing API data. Team names remain unlinked
until a functioning team destination exists. No dependency was added.

Local demo preview:
`http://127.0.0.1:5173/competitions?source=demo&competition=dddddddd-dddd-dddd-dddd-000000000001&season=dddddddd-dddd-dddd-dddd-000000000011`.

Browser verification artifacts are in `.verification/standings-v2-*` at the
worktree root. Headless Edge checks use synthetic intercepted API responses,
not a running backend. Both themes were checked at 1440, 768, 390 and 320px,
with no page overflow, keyboard scrolling, tooltip bounds/Escape, reduced motion,
unchanged resource request counts and demo isolation. Manual screen-reader
testing and a deployed backend connection remain outside this verification.

Production hosting needs an SPA fallback to `index.html` for client routes and
same-origin routing for `/api`. Hosting and deployment are outside this change.
