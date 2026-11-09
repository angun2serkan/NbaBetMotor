const assert = require('node:assert/strict');
const { test } = require('node:test');
const { readSnapshot } = require('./parse.js');

const url = 'https://www.bilyoner.com/mac-karti/basketbol/3276089/oranlar/1';
const totalTitle = 'Toplam Sayı Alt/Üst (Uzt. Dahil)';
const handicapTitle = 'Handikaplı Maç Sonucu (Uzt. Dahil)';

function element(classes, textContent, children = []) {
  const names = new Set(classes.split(' '));
  const node = {
    classList: { contains: name => names.has(name) },
    textContent,
    querySelectorAll(selector) {
      return children.flatMap(child => [
        ...(child.classList.contains(selector.slice(1)) ? [child] : []),
        ...child.querySelectorAll(selector),
      ]);
    },
    querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; },
    closest(selector) { return names.has(selector.slice(1)) ? this : this.parent?.closest(selector) ?? null; },
    checkVisibility() { return !names.has('hidden') && (this.parent?.checkVisibility() ?? true); },
  };
  for (const child of children) child.parent = node;
  return node;
}

const cell = (name, value, extra = '') => element(`odd ${extra}`, '', [
  element('odd__name', name), element('odd__value', value),
]);
const row = (className, ...choices) => element(`odd-list ${className}`, '', choices);
const market = (title, ...rows) => element('market-box', '', [element('market-box__header', title), ...rows]);
const team = name => element('quarter-scoreboard-mc__team-name-main', name);
const game = (...markets) => element('', '', [
  team(' Indiana Pacers '), team('Denver\u00a0Nuggets'), element('quarter-scoreboard-mc__timer-badge', "2ÇS'"), ...markets,
]);
const price = odds => ({ odds, status: 'open' });

test('reads both exact market headings and preserves distinct handicap sides for the same line', () => {
  const snapshot = readSnapshot(game(
    market(totalTitle,
      row('', cell('171,5 Alt', '1.62'), cell('Sayı', '171,5'), cell('171,5 Üst', '1.46')),
      row('', cell('172,5 Alt', '1.53'), cell('Sayı', '172,5'), cell('172,5 Üst', '1.54')),
      row('', cell('173,5 Alt', '1.45'), cell('Sayı', '173,5'), cell('173,5 Üst', '1.62'))),
    market(handicapTitle,
      row('odd-list--16', cell('HMS 1', '1.69'), cell('Handikap', '0,5', 'odd--2'), cell('HMS 2', '—')),
      row('odd-list--16', cell('HMS 1', '1,82'), cell('Handikap', '0,5', 'odd--3'), cell('HMS 2', '1,99'))),
    market('İlk Yarı Toplam Sayı Alt/Üst', row('', cell('218,5 Alt', '1.01'))),
  ), url + '?source=live#odds');
  assert.deepEqual(snapshot, {
    eventId: '3276089', sourceUrl: url, teams: ['Indiana Pacers', 'Denver Nuggets'], clock: "2ÇS'",
    markets: {
      totals: [
        { line: 171.5, under: price(1.62), over: price(1.46) },
        { line: 172.5, under: price(1.53), over: price(1.54) },
        { line: 173.5, under: price(1.45), over: price(1.62) },
      ],
      handicaps: [
        { line: 0.5, side: 'team1', hms1: price(1.69), hms2: { odds: null, status: 'closed' } },
        { line: 0.5, side: 'team2', hms1: price(1.82), hms2: price(1.99) },
      ],
    },
  });
});

test('separates missing and empty markets, absent choices, explicit closure, and unknown values', () => {
  const parsed = readSnapshot(game(market(totalTitle,
    row('', cell('Alt', '2,05', 'odd--closed'), cell('Sayı', '166,5'), cell('Üst', 'yükleniyor')),
    row('', cell('167,5 Alt', '1,70'), cell('168,5 Üst', '1.76')),
    row('', cell('169,5 Alt', '1,75')),
  )), url);
  assert.deepEqual(parsed.markets, {
    totals: [
      { line: 166.5, under: { odds: null, status: 'closed' }, over: { odds: null, status: null } },
      { line: null, under: price(1.7), over: price(1.76) },
      { line: 169.5, under: price(1.75), over: null },
    ],
    handicaps: null,
  });
  assert.deepEqual(readSnapshot(game(market(handicapTitle)), url).markets, { totals: null, handicaps: [] });
});

test('does not guess the side from cell order or count hidden markup', () => {
  const parsed = readSnapshot(game(market(handicapTitle,
    row('odd-list--16', cell('HMS 2', '1,60'), cell('Handikap', '0'), cell('HMS 1', '1,90', 'hidden')),
    row('odd-list--16', cell('Handikap', '3,5', 'odd--2 odd--3'), cell('HMS 1', '1,74')),
  )), url);
  assert.deepEqual(parsed.markets.handicaps, [
    { line: 0, side: null, hms1: null, hms2: price(1.6) },
    { line: 3.5, side: null, hms1: price(1.74), hms2: null },
  ]);
  assert.equal(readSnapshot(element('', '', [team('Indiana Pacers'), team('Denver Nuggets')]), url).clock, null);
});

test('requires a Bilyoner basketball odds detail and exactly two nonempty team names', () => {
  for (const location of [
    '/mac-karti/basketbol/3276089/oranlar/1',
    'https://www.bilyoner.com/canli-iddaa/basketbol',
    'https://www.bilyoner.com/mac-karti/futbol/3276089/oranlar/1',
    url.replace('www.bilyoner.com', 'www.bilyoner.com.example'),
    url.replace('https:', 'http:'),
  ]) assert.equal(readSnapshot(game(), location), null);
  assert.equal(readSnapshot(element('', '', [team('Indiana Pacers')]), url), null);
  assert.equal(readSnapshot(element('', '', [team('Indiana Pacers'), team(''), team('Denver Nuggets')]), url), null);
});
