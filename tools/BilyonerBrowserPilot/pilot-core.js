(() => {
  const listingUrl = 'https://www.bilyoner.com/canli-iddaa/basketbol';
  const origin = new URL(listingUrl).origin;
  const listingPath = /^\/canli-iddaa\/(?:basketbol|tumu)\/?$/;
  const detailPath = /^\/mac-karti\/basketbol\/(\d+)\/oranlar\/1\/?$/;
  const aliases = [
    ['ATL', 'Atlanta Hawks', 'Atlanta'], ['BOS', 'Boston Celtics', 'Boston'],
    ['BKN', 'Brooklyn Nets', 'Brooklyn'], ['CHA', 'Charlotte Hornets', 'Charlotte', 'Hornets'],
    ['CHI', 'Chicago Bulls', 'Chicago'], ['CLE', 'Cleveland Cavaliers', 'Cleveland', 'Cavaliers'],
    ['DAL', 'Dallas Mavericks', 'Dallas'], ['DEN', 'Denver Nuggets', 'Denver'],
    ['DET', 'Detroit Pistons', 'Detroit', 'Pistons'], ['GSW', 'Golden State Warriors', 'Golden State', 'Golden St.'],
    ['HOU', 'Houston Rockets', 'Houston'], ['IND', 'Indiana Pacers', 'Indiana'],
    ['LAC', 'LA Clippers', 'Los Angeles Clippers', 'L.A. Clippers', 'LA CL'],
    ['LAL', 'Los Angeles Lakers', 'LA Lakers', 'L.A. Lakers', 'LA LK'],
    ['MEM', 'Memphis Grizzlies', 'Memphis'], ['MIA', 'Miami Heat', 'Miami'],
    ['MIL', 'Milwaukee Bucks', 'Milwaukee'], ['MIN', 'Minnesota Timberwolves', 'Minnesota'],
    ['NOP', 'New Orleans Pelicans', 'New Orleans'], ['NYK', 'New York Knicks', 'New York'],
    ['OKC', 'Oklahoma City Thunder', 'Oklahoma City', 'Oklahoma'],
    ['ORL', 'Orlando Magic', 'Orlando'], ['PHI', 'Philadelphia 76ers', 'Philadelphia'],
    ['PHX', 'Phoenix Suns', 'Phoenix'], ['POR', 'Portland Trail Blazers', 'Portland'],
    ['SAC', 'Sacramento Kings', 'Sacramento'], ['SAS', 'San Antonio Spurs', 'San Antonio'],
    ['TOR', 'Toronto Raptors', 'Toronto'], ['UTA', 'Utah Jazz', 'Utah'],
    ['WAS', 'Washington Wizards', 'Washington', 'Wizards'],
  ];
  const normalize = value => typeof value === 'string' ? value.toLowerCase().replace(/ı/g, 'i')
    .normalize('NFD').replace(/\p{Diacritic}/gu, '').replace(/[^a-z0-9]/g, '') : '';
  const teamKeys = new Map(aliases.flatMap(([code, ...names]) =>
    [code, ...names].map(name => [normalize(name), code])));

  function sameTeams(fixture, teams) {
    if (!Array.isArray(teams) || teams.length !== 2) return false;
    const [home, away] = [fixture.homeTeam, fixture.awayTeam].map(name => teamKeys.get(normalize(name)));
    const [first, second] = teams.map(name => teamKeys.get(normalize(name)));
    return Boolean(home && away && home !== away
      && (first === home && second === away || first === away && second === home));
  }

  function page(value) {
    try {
      const url = new URL(value);
      if (url.origin !== origin || url.username || url.password) return null;
      const eventId = detailPath.exec(url.pathname)?.[1];
      if (eventId) return { kind: 'detail', eventId, url: origin + url.pathname };
      if (listingPath.test(url.pathname)) return { kind: 'listing', url: listingUrl };
    } catch { /* Unknown URL. */ }
    return null;
  }

  function fingerprint(snapshot) {
    const phase = snapshot.clock?.replace(/\s+\d{1,2}:\d{2}(?:[.,]\d+)?$/, '');
    return JSON.stringify([snapshot.eventId, snapshot.teams, phase, snapshot.markets]);
  }

  function halftimeClock(clock) {
    if (typeof clock !== 'string') return null;
    const phase = clock.toLocaleLowerCase('tr-TR').trim();
    if (/^2çs['’]?(?: 00:00)?$/u.test(phase)) return "2ÇS'";
    if (phase === 'devre arası') return 'Devre Arası';
    return phase === 'ilk yarı sonu' ? 'İlk Yarı Sonu' : null;
  }

  function hasOpenOdds(markets) {
    const open = value => value?.status === 'open' && Number.isFinite(value.odds);
    return Boolean(markets?.totals?.some(row => Number.isFinite(row.line) && (open(row.under) || open(row.over)))
      || markets?.handicaps?.some(row => Number.isFinite(row.line) && ['team1', 'team2'].includes(row.side) && (open(row.hms1) || open(row.hms2))));
  }

  function forUpload(snapshot) {
    const validNumber = (value, min) => typeof value === 'number' && value >= min && value <= 999.99 && value === Number(value.toFixed(2));
    const selection = value => value?.status === 'closed' ? { odds: null, status: 'closed' }
      : value?.status === 'open' && validNumber(value.odds, 1) ? value : null;
    function rows(source, handicap) {
      if (source == null) return null;
      const unique = new Map();
      for (const row of source) {
        if (!validNumber(row.line, handicap ? 0 : 0.01) || (handicap && !['team1', 'team2'].includes(row.side))) continue;
        const value = handicap ? { line: row.line, side: row.side, hms1: selection(row.hms1), hms2: selection(row.hms2) }
          : { line: row.line, under: selection(row.under), over: selection(row.over) };
        const key = handicap ? `${row.line}/${row.side}` : row.line;
        if (!unique.has(key)) unique.set(key, value);
        else if (JSON.stringify(unique.get(key)) !== JSON.stringify(value)) unique.set(key, null);
      }
      return [...unique.values()].filter(Boolean).slice(0, 50);
    }
    const clock = halftimeClock(snapshot.clock);
    const markets = { totals: rows(snapshot.markets?.totals, false), handicaps: rows(snapshot.markets?.handicaps, true) };
    return clock && hasOpenOdds(markets) ? { ...snapshot, clock, markets } : null;
  }

  function validNight(value) {
    if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
    const instant = new Date(value + 'T00:00:00Z');
    return Number.isFinite(instant.getTime()) && instant.toISOString().slice(0, 10) === value;
  }

  function istanbulNight(value = new Date()) {
    const formatter = new Intl.DateTimeFormat('en-CA', {
      timeZone: 'Europe/Istanbul', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', hourCycle: 'h23',
    });
    const parts = Object.fromEntries(formatter.formatToParts(value).map(part => [part.type, part.value]));
    const day = `${parts.year}-${parts.month}-${parts.day}`;
    return Number(parts.hour) >= 12 ? day : new Date(Date.parse(day) - 86_400_000).toISOString().slice(0, 10);
  }

  const core = { listingUrl, sameTeams, page, fingerprint, halftimeClock, forUpload, validNight, istanbulNight };
  globalThis.BilyonerPilotCore = core;
  if (typeof module === 'object' && module.exports) module.exports = core;
})();
