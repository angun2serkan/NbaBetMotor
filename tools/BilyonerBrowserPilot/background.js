importScripts('pilot-core.js');

const core = globalThis.BilyonerPilotCore;
const storageKey = 'bilyonerPilot';
const secretKey = 'bilyonerPilotApiKey';
const epochKey = 'bilyonerPilotTabEpoch';
const alarmName = 'bilyoner-pilot';
const apiBase = 'http://127.0.0.1:5081/api/halftime/bilyoner';
const maxOutbox = 300;
const maxSnapshots = 400;
const earlyMs = 10 * 60_000;
const trackingMs = 6 * 60 * 60_000;
const staleControlMs = 60_000;
const retryLimit = 10;
const deliveryConcurrency = 3;
const statuses = new Set(['not-listed', 'ambiguous', 'league-unknown', 'opening', 'blocked',
  'detail-loading', 'identity-mismatch', 'watching', 'second-half', 'markets-unavailable']);
let changes = Promise.resolve();
let work;
let rerun = false;
let refreshRequested = false;
let epochPromise;

const privateStorage = chrome.storage.local.setAccessLevel({ accessLevel: 'TRUSTED_CONTEXTS' });

function tabEpoch() {
  epochPromise ??= (async () => {
    const stored = (await chrome.storage.session.get(epochKey))[epochKey];
    const epoch = stored || crypto.randomUUID();
    if (!stored) await chrome.storage.session.set({ [epochKey]: epoch });
    return epoch;
  })();
  return epochPromise;
}

async function readState() {
  const previous = (await chrome.storage.local.get(storageKey))[storageKey] ?? {};
  const currentEpoch = await tabEpoch();
  const jobs = (previous.jobs ?? []).map(job => previous.epoch === currentEpoch ? job : { ...job, tabId: null });
  return {
    outbox: [], snapshots: [], saved: 0, rejected: 0, dropped: 0,
    ...previous, jobs, enabled: previous.enabled === true, epoch: currentEpoch,
  };
}

function update(edit) {
  const result = changes.then(async () => {
    const state = await readState();
    const value = await edit(state);
    await chrome.storage.local.set({ [storageKey]: state });
    return value;
  });
  changes = result.catch(() => {});
  return result;
}

async function request(path, key, body) {
  const response = await fetch(apiBase + path, {
    method: body ? 'POST' : 'GET',
    headers: { Accept: 'application/json', 'X-Bilyoner-Pilot-Key': key, ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
    signal: AbortSignal.timeout(6000),
    redirect: 'error',
    credentials: 'omit',
  });
  if (!response.ok) {
    const error = new Error(`Yerel API HTTP ${response.status} döndürdü.`);
    error.auth = response.status === 401 || response.status === 403;
    error.permanent = response.status >= 400 && response.status < 500 && response.status !== 429;
    throw error;
  }
  if (path === '/status') return null;
  const text = await response.text();
  return text ? JSON.parse(text) : null;
}

function validFixture(fixture) {
  return fixture && typeof fixture.nbaGameId === 'string' && /^\d{10}$/.test(fixture.nbaGameId)
    && Number.isFinite(Date.parse(fixture.scheduledStartAtUtc))
    && core.sameTeams(fixture, [fixture.homeTeam, fixture.awayTeam]);
}

function assignment(job) {
  return job ? { nbaGameId: job.nbaGameId, homeTeam: job.homeTeam, awayTeam: job.awayTeam, eventId: job.eventId } : null;
}

function senderJob(state, sender) {
  if (!state.enabled || Date.now() - (state.lastWorkAt ?? 0) > staleControlMs || sender.frameId !== 0 || !core.page(sender.url))
    return null;
  return state.jobs.find(job => job.tabId === sender.tab?.id) ?? null;
}

function verifyDetail(job, sender, detail) {
  const viewed = core.page(sender.url);
  const claimed = core.page(detail?.sourceUrl);
  return viewed?.kind === 'detail' && claimed?.eventId === viewed.eventId && detail.eventId === viewed.eventId
    && (!job.eventId || job.eventId === viewed.eventId) && core.sameTeams(job, detail.teams);
}

function bindDetail(job, detail) {
  job.eventId = detail.eventId;
  job.sourceUrl = core.page(detail.sourceUrl).url;
}

async function capture(message, sender) {
  const snapshot = message.snapshot;
  const result = await update(state => {
    const job = senderJob(state, sender);
    if (!job || !snapshot || !verifyDetail(job, sender, snapshot) || JSON.stringify(snapshot).length > 10_000)
      return { accepted: false };
    const upload = core.forUpload(snapshot);
    if (!upload) return { accepted: false };
    const at = Date.parse(snapshot.observedAtUtc);
    if (!Number.isFinite(at) || Math.abs(Date.now() - at) > 60_000) return { accepted: false };
    bindDetail(job, snapshot);
    job.status = 'halftime';
    job.lastSnapshotAt = snapshot.observedAtUtc;
    const key = core.fingerprint(upload);
    if (key === job.savedFingerprint) return { accepted: true, settled: true };
    if (key === job.lastFingerprint && at - (job.lastSentAt ?? 0) < 15_000) return { accepted: true };
    job.lastFingerprint = key;
    job.lastSentAt = at;
    const entry = { id: crypto.randomUUID(), nbaGameId: job.nbaGameId, snapshot: upload, attempts: 0, nextAt: Date.now() };
    if (state.outbox.length >= maxOutbox) {
      state.outbox.shift();
      state.dropped++;
    }
    state.outbox.push(entry);
    state.snapshots = [...state.snapshots, snapshot].slice(-maxSnapshots);
    return { accepted: true };
  });
  if (result.accepted && !result.settled) kick();
  return result;
}

async function closeOwnedTabs(jobs) {
  await Promise.all(jobs.filter(job => Number.isInteger(job.tabId)).map(async job => {
    try {
      const tab = await chrome.tabs.get(job.tabId);
      if (core.page(tab.url || tab.pendingUrl) || (tab.url || tab.pendingUrl) === 'about:blank')
        await chrome.tabs.remove(job.tabId);
    } catch { /* Tab already closed. */ }
  }));
}

function sameFixture(previous, next) {
  return Date.parse(previous?.scheduledStartAtUtc) === Date.parse(next.scheduledStartAtUtc)
    && core.sameTeams(previous, [next.homeTeam, next.awayTeam]);
}

async function applyWork(reply) {
  if (typeof reply?.enabled !== 'boolean' || !Array.isArray(reply.fixtures))
    throw new Error('Yerel API geçerli çalışma durumu döndürmedi.');
  const fixtures = [...new Map(reply.fixtures.filter(validFixture).map(row => [row.nbaGameId, row])).values()];
  const closed = await update(state => {
    const existing = new Map(state.jobs.map(job => [job.nbaGameId, job]));
    const next = fixtures.map(fixture => {
      const previous = existing.get(fixture.nbaGameId);
      const prior = sameFixture(previous, fixture) ? previous : { tabId: null, status: 'waiting' };
      return { ...prior, ...fixture, tabId: reply.enabled ? prior.tabId : null };
    });
    const kept = new Set(next.map(job => job.tabId));
    const detached = state.jobs.filter(job => !kept.has(job.tabId));
    state.jobs = next;
    state.enabled = reply.enabled;
    state.lastWorkAt = Date.now();
    state.controlFailed = false;
    state.error = null;
    delete state.night;
    delete state.fixtures;
    return detached;
  });
  await closeOwnedTabs(closed);
}

async function messageFromPopup(message) {
  switch (message.type) {
    case 'pilot-state':
      return { accepted: true, state: await readState(), hasKey: Boolean((await chrome.storage.local.get(secretKey))[secretKey]) };
    case 'pilot-pair': {
      const supplied = typeof message.apiKey === 'string' ? message.apiKey.trim() : '';
      const key = supplied || (await chrome.storage.local.get(secretKey))[secretKey];
      if (!key || key.length < 32 || key.length > 256 || /[\r\n]/.test(key))
        return { accepted: false, error: 'En az 32 karakterli yerel API anahtarını girin.' };
      const reply = await request('/work', key);
      await privateStorage;
      await applyWork(reply);
      await chrome.storage.local.set({ [secretKey]: key });
      await armAlarm();
      kick(true);
      return { accepted: true };
    }
    default:
      return { accepted: false };
  }
}

async function handle(message, sender) {
  if (sender.id !== chrome.runtime.id) return { accepted: false };
  if (sender.url === chrome.runtime.getURL('popup.html')) return messageFromPopup(message ?? {});
  if (message?.type === 'pilot-capture') return capture(message, sender);
  if (message?.type === 'pilot-attach') return { job: assignment(senderJob(await readState(), sender)) };
  if (message?.type === 'pilot-tab-status' && statuses.has(message.status)) {
    const result = await update(state => {
      const job = senderJob(state, sender);
      if (!job || (message.detail && !verifyDetail(job, sender, message.detail))) return { accepted: false };
      if (message.detail) bindDetail(job, message.detail);
      job.status = message.status;
      return { accepted: true };
    });
    if (result.accepted && message.status === 'second-half') kick();
    return result;
  }
  return { accepted: false };
}

async function reconcile(job, now) {
  const start = Date.parse(job.scheduledStartAtUtc);
  if (now < start - earlyMs) return;
  if (job.status === 'second-half' || now >= start + trackingMs) {
    const status = job.status === 'second-half' ? job.status : 'expired';
    if (job.status === status && job.tabId === null) return;
    const retired = await update(state => {
      const current = state.jobs.find(row => row.nbaGameId === job.nbaGameId);
      if (!sameFixture(current, job) || current.tabId !== job.tabId) return false;
      current.tabId = null;
      current.status = status;
      return true;
    });
    if (retired) await closeOwnedTabs([job]);
    return;
  }
  if (Number.isInteger(job.tabId)) {
    try {
      const tab = await chrome.tabs.get(job.tabId);
      if (core.page(tab.pendingUrl || tab.url)) {
        await chrome.tabs.sendMessage(job.tabId, { type: 'pilot-watch', job: assignment(job) }).catch(() => {});
        return;
      }
    } catch { /* Missing tabs are recreated below. */ }
  }

  const tab = await chrome.tabs.create({ url: 'about:blank', active: false });
  const assigned = await update(state => {
    const current = state.jobs.find(row => row.nbaGameId === job.nbaGameId);
    if (!state.enabled || !sameFixture(current, job) || current.tabId !== job.tabId) return false;
    current.tabId = tab.id;
    current.status = job.sourceUrl ? 'detail-loading' : 'not-listed';
    return true;
  });
  if (!assigned) { await closeOwnedTabs([{ tabId: tab.id }]); return; }
  await chrome.tabs.update(tab.id, { url: job.sourceUrl || core.listingUrl, autoDiscardable: false });
}

async function deliver(batch, key) {
  let results;
  try {
    const reply = await request(`/games/${batch[0].nbaGameId}/observations`, key, {
      observations: batch.map(entry => entry.snapshot),
    });
    if (!Array.isArray(reply?.results) || reply.results.length !== batch.length
      || reply.results.some((result, index) => !['saved', 'duplicate', 'pending', 'rejected'].includes(result?.status)
        || Date.parse(result.observedAtUtc) !== Date.parse(batch[index].snapshot.observedAtUtc)))
      throw new Error('Yerel API gözlem sonucunu doğrulamadı.');
    results = reply.results;
  } catch (failure) {
    if (failure.auth) { kick(true); return; }
    const message = failure.permanent ? failure.message : 'Yerel API’ye ulaşılamadı. Gözlemler yeniden denenecek.';
    results = batch.map(() => ({ status: failure.permanent ? 'rejected' : 'pending', message }));
  }
  await update(state => {
    const byId = new Map(batch.map((entry, index) => [entry.id, results[index]]));
    state.outbox = state.outbox.filter(entry => {
      const result = byId.get(entry.id);
      if (!result) return true;
      const job = state.jobs.find(row => row.nbaGameId === entry.nbaGameId);
      const message = typeof result.message === 'string' ? result.message.slice(0, 250) : null;
      if (result.status === 'saved' || result.status === 'duplicate') {
        state.saved++;
        if (job) {
          job.saved = (job.saved ?? 0) + 1;
          job.savedFingerprint = core.fingerprint(entry.snapshot);
          job.error = null;
        }
        return false;
      }
      if (result.status === 'pending' && ++entry.attempts < retryLimit) {
        entry.nextAt = Date.now() + Math.min(120_000, 15_000 * 2 ** (entry.attempts - 1));
        if (job) job.error = message;
        return true;
      }
      state.rejected++;
      if (job) job.error = result.status === 'pending' ? 'Gözlem yeniden deneme sınırına ulaştı.' : message || 'Gözlem kabul edilmedi.';
      return false;
    });
  });
}

async function synchronize(key) {
  try {
    await applyWork(await request('/work', key));
    return true;
  } catch (failure) {
    const detached = await update(state => {
      state.controlFailed = true;
      state.error = failure.permanent ? failure.message : 'Yerel API çalışma durumuna ulaşılamadı.';
      if (failure.permanent || Date.now() - (state.lastWorkAt ?? 0) > staleControlMs) {
        state.enabled = false;
        const owned = state.jobs;
        state.jobs = owned.map(job => ({ ...job, tabId: null }));
        return owned;
      }
      return [];
    });
    await closeOwnedTabs(detached);
    return false;
  }
}

async function heartbeat(key) {
  const state = await readState();
  const jobs = state.jobs.slice(0, 60).map(job => ({
    nbaGameId: job.nbaGameId,
    status: job.status ?? 'waiting',
    lastSnapshotAtUtc: job.lastSnapshotAt ?? null,
    saved: job.saved ?? 0,
    error: job.error ?? null,
  }));
  try {
    await request('/status', key, { jobs });
  } catch {
    await update(current => { current.error ??= 'Yerel API’ye eklenti durumu gönderilemedi.'; });
  }
}

async function reconcileJobs(jobs, now) {
  for (let index = 0; index < jobs.length; index += deliveryConcurrency) {
    const results = await Promise.allSettled(jobs.slice(index, index + deliveryConcurrency).map(job => reconcile(job, now)));
    if (results.some(result => result.status === 'rejected'))
      await update(state => { state.error = 'Chrome maç sekmesi hazırlanamadı.'; });
  }
}

async function cycle(refresh) {
  const key = (await chrome.storage.local.get(secretKey))[secretKey];
  if (!key || (refresh && !await synchronize(key))) return;
  const state = await readState();
  if (!state.enabled) {
    if (refresh) await heartbeat(key);
    return;
  }
  if (state.controlFailed || Date.now() - (state.lastWorkAt ?? 0) > staleControlMs) return;
  const now = Date.now();
  const due = state.outbox.filter(entry => entry.nextAt <= now).sort((left, right) => left.nextAt - right.nextAt);
  const batches = [...new Set(due.map(entry => entry.nbaGameId))].slice(0, deliveryConcurrency)
    .map(id => due.filter(entry => entry.nbaGameId === id).slice(0, 6));
  const results = await Promise.allSettled([...batches.map(batch => deliver(batch, key)), reconcileJobs(state.jobs, now)]);
  if (due.length > batches.flat().length && results.slice(0, batches.length).every(result => result.status === 'fulfilled'))
    rerun = true;
  if (results.some(result => result.status === 'rejected'))
    await update(current => { current.error = 'Chrome maç sekmesi veya gönderim kuyruğu hazırlanamadı.'; });
  if (refresh) await heartbeat(key);
}

function kick(refresh = false) {
  refreshRequested ||= refresh;
  if (work) { rerun = true; return; }
  const synchronizeNow = refreshRequested;
  refreshRequested = false;
  work = cycle(synchronizeNow).catch(() => update(state => { state.error = 'Chrome maç sekmesi hazırlanamadı.'; }))
    .finally(() => {
      work = null;
      if (rerun) { rerun = false; kick(); }
    });
}

async function armAlarm() {
  await chrome.alarms.create(alarmName, { periodInMinutes: 0.5 });
}

async function recover() {
  if (!(await chrome.storage.local.get(secretKey))[secretKey]) return;
  await armAlarm();
  kick(true);
}

chrome.runtime.onMessage.addListener((message, sender, respond) => {
  handle(message, sender).then(respond, failure => respond({
    accepted: false, error: failure.permanent ? failure.message : 'Yerel API’ye bağlanılamadı. Pilot sunucusunu kontrol edin.',
  }));
  return true;
});
chrome.alarms.onAlarm.addListener(alarm => { if (alarm.name === alarmName) kick(true); });
chrome.runtime.onInstalled.addListener(() => { void recover(); });
chrome.runtime.onStartup.addListener(() => { void recover(); });
chrome.tabs.onRemoved.addListener(tabId => {
  void readState().then(state => {
    if (state.enabled && state.jobs.some(job => job.tabId === tabId)) kick();
  });
});
