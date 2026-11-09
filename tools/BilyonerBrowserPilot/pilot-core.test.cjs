const assert = require('node:assert/strict');
const { test } = require('node:test');
const { sameTeams, page, validNight, istanbulNight, halftimeClock, forUpload } = require('./pilot-core.js');

test('only unambiguous exact aliases match and presentation order may differ', () => {
  const fixture = { awayTeam: 'Washington Wizards', homeTeam: 'Detroit Pistons' };
  assert.equal(sameTeams(fixture, ['Detroit', 'Washington']), true);
  assert.equal(sameTeams(fixture, ['Wizards', 'Pistons']), true);
  assert.equal(sameTeams(fixture, ['Washington Wizards (2K)', 'Detroit']), false);
  assert.equal(sameTeams({ awayTeam: 'LA Clippers', homeTeam: 'Los Angeles Lakers' }, ['Los Angeles', 'LA Lakers']), false);
});

test('uses a noon-to-noon Istanbul night and trusts only Bilyoner fixture pages', () => {
  assert.equal(istanbulNight(new Date('2026-11-09T08:59:00Z')), '2026-11-08');
  assert.equal(istanbulNight(new Date('2026-11-09T09:00:00Z')), '2026-11-09');
  assert.equal(validNight('2026-02-29'), false);
  assert.equal(page('https://www.bilyoner.com/canli-iddaa/tumu').kind, 'listing');
  assert.equal(page('https://www.bilyoner.com.example/mac-karti/basketbol/32701/oranlar/1'), null);
});

test('upload rejects live periods and preserves only unambiguous validated market rows', () => {
  const open = { odds: 1.65, status: 'open' };
  const unknown = { odds: null, status: null };
  const closed = { odds: null, status: 'closed' };
  const raw = { clock: '2ÇS’ 00:00', markets: {
    totals: [
      { line: 219.5, under: open, over: unknown },
      { line: 219.5, under: open, over: unknown },
      { line: null, under: open, over: closed },
      { line: 222.5, under: open, over: closed },
      { line: 222.5, under: closed, over: open },
    ],
    handicaps: [
      { line: 0.5, side: 'team2', hms1: { odds: 1.123, status: 'open' }, hms2: closed },
      { line: 0.5, side: null, hms1: open, hms2: open },
    ],
  } };
  assert.deepEqual(forUpload(raw), { clock: "2ÇS'", markets: {
    totals: [{ line: 219.5, under: open, over: null }],
    handicaps: [{ line: 0.5, side: 'team2', hms1: null, hms2: closed }],
  } });
  assert.equal(raw.markets.totals[0].over, unknown);
  assert.equal(halftimeClock('İLK YARI SONU'), 'İlk Yarı Sonu');
  assert.equal(forUpload({ ...raw, clock: '3Ç 12:00' }), null);
  assert.equal(forUpload({ clock: 'Devre Arası', markets: { totals: [{ line: 219.5, under: closed }] } }), null);
});
