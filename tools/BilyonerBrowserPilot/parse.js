(() => {
  const totalTitle = 'Toplam Sayı Alt/Üst (Uzt. Dahil)';
  const handicapTitle = 'Handikaplı Maç Sonucu (Uzt. Dahil)';

  const text = node => node?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  const shown = node => !node.checkVisibility || node.checkVisibility({ visibilityProperty: true });
  const elements = (root, selector) => [...root.querySelectorAll(selector)].filter(shown);

  function decimal(value) {
    if (!/^\d+(?:[.,]\d+)?$/.test(value)) return null;
    const parsed = Number(value.replace(',', '.'));
    return Number.isFinite(parsed) ? parsed : null;
  }

  function cells(row) {
    return elements(row, '.odd').map(node => ({
      node,
      name: text(node.querySelector('.odd__name')),
      value: text(node.querySelector('.odd__value')),
    }));
  }

  function selection(cell) {
    if (!cell) return null;
    if (cell.node.classList.contains('odd--closed') || cell.value === '—')
      return { odds: null, status: 'closed' };
    const odds = decimal(cell.value);
    return odds !== null && odds >= 1 ? { odds, status: 'open' } : { odds: null, status: null };
  }

  function readTotal(row) {
    const choices = cells(row);
    const under = choices.find(cell => /^(?:\d+(?:[.,]\d+)? )?Alt$/.test(cell.name));
    const over = choices.find(cell => /^(?:\d+(?:[.,]\d+)? )?Üst$/.test(cell.name));
    const center = choices.find(cell => cell.name === 'Sayı');
    if (!under && !over && !center) return null;

    const displayed = new Set([
      decimal(under?.name.split(' ')[0] ?? ''),
      decimal(over?.name.split(' ')[0] ?? ''),
      decimal(center?.value ?? ''),
    ].filter(value => value !== null));
    return {
      line: displayed.size === 1 ? displayed.values().next().value : null,
      under: selection(under),
      over: selection(over),
    };
  }

  function readHandicap(row) {
    const choices = cells(row);
    const hms1 = choices.find(cell => cell.name === 'HMS 1');
    const hms2 = choices.find(cell => cell.name === 'HMS 2');
    const center = choices.find(cell => cell.name === 'Handikap');
    if (!hms1 && !hms2 && !center) return null;

    const team1 = center?.node.classList.contains('odd--2') === true;
    const team2 = center?.node.classList.contains('odd--3') === true;
    return {
      line: decimal(center?.value ?? ''),
      side: team1 === team2 ? null : team1 ? 'team1' : 'team2',
      hms1: selection(hms1),
      hms2: selection(hms2),
    };
  }

  function market(document, title, readRow) {
    const headers = elements(document, '.market-box__header').filter(header => text(header) === title);
    if (!headers.length) return null;
    const boxes = new Set(headers.map(header => header.closest('.market-box')).filter(Boolean));
    return [...boxes].flatMap(box => elements(box, '.odd-list').map(readRow).filter(Boolean));
  }

  function readSnapshot(document, url) {
    let page;
    try { page = new URL(url); } catch { return null; }
    const eventId = page.pathname.match(/^\/mac-karti\/basketbol\/(\d+)\/oranlar\/1\/?$/)?.[1];
    if (!eventId || page.protocol !== 'https:' || !['www.bilyoner.com', 'bilyoner.com'].includes(page.hostname)
      || page.username || page.password || page.port) return null;

    const teams = elements(document, '.quarter-scoreboard-mc__team-name-main').map(text);
    if (teams.length !== 2 || teams.some(team => !team) || teams[0] === teams[1]) return null;
    const clock = elements(document, '.quarter-scoreboard-mc__timer-badge')[0];
    return {
      eventId,
      sourceUrl: page.origin + page.pathname,
      teams,
      clock: text(clock) || null,
      markets: {
        totals: market(document, totalTitle, readTotal),
        handicaps: market(document, handicapTitle, readHandicap),
      },
    };
  }

  const parser = { readSnapshot };
  globalThis.BilyonerPilotParser = parser;
  if (typeof module === 'object' && module.exports) module.exports = parser;
})();
