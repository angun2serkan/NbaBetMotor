const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { setImmediate: waitForRead } = require('node:timers/promises');
const { test } = require('node:test');
const { runInNewContext } = require('node:vm');
const core = require('./pilot-core.js');

const script = readFileSync(require.resolve('./content.js'), 'utf8');
const job = { nbaGameId: '0022600205', awayTeam: 'Washington Wizards', homeTeam: 'Detroit Pistons' };

async function discover(rows) {
  const clicked = [];
  const statuses = [];
  const document = {
    body: { textContent: '' },
    querySelectorAll: selector => {
      assert.equal(selector, '.event-row-live');
      return rows.map(({ title, hidden }) => ({
        checkVisibility: () => !hidden,
        querySelector: selector => {
          assert.equal(selector, 'a.event-row-live__title__teams__names');
          return { getAttribute: name => name === 'title' ? title : null, click: () => clicked.push(title) };
        },
      }));
    },
  };
  runInNewContext(script, {
    BilyonerPilotCore: core,
    document,
    location: { href: core.listingUrl },
    MutationObserver: class { observe() {} disconnect() {} },
    queueMicrotask,
    clearInterval() {},
    setInterval() {},
    window: { addEventListener() {} },
    chrome: { runtime: {
      onMessage: { addListener() {} },
      async sendMessage(message) {
        if (message.type === 'pilot-attach') return { job };
        statuses.push(message.status);
        return { accepted: true };
      },
    } },
  });
  await waitForRead();
  return { clicked, statuses };
}

test('opens a unique unordered team match without league markup', async () => {
  assert.deepEqual(await discover([
    { title: 'Wizards - Detroit' },
    { title: 'Detroit - Washington', hidden: true },
    { title: 'Detroit - Memphis' },
  ]), { clicked: ['Wizards - Detroit'], statuses: ['opening'] });
});

test('leaves duplicate team matches unopened', async () => {
  assert.deepEqual(await discover([
    { title: 'Wizards - Detroit' },
    { title: 'Detroit - Washington' },
  ]), { clicked: [], statuses: ['ambiguous'] });
});

test('leaves a one-team or partial-name match unopened', async () => {
  assert.deepEqual(await discover([
    { title: 'Detroit - Atlanta' },
    { title: 'Detroit - Washington Generals' },
  ]), { clicked: [], statuses: ['not-listed'] });
});
