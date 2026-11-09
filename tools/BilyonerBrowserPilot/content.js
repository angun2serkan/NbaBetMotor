(() => {
  const core = globalThis.BilyonerPilotCore;
  const rowSelector = '.event-row-live';
  const teamSelector = 'a.event-row-live__title__teams__names';
  const nbaLabels = new Set(['nba', 'nba ligi', 'abd nba', 'abd nba ligi']);
  const text = node => node?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  const visible = node => !node.checkVisibility || node.checkVisibility({ visibilityProperty: true });
  let job;
  let queued = false;
  let writing = false;
  let dirty = false;
  let lastSent;
  let lastSentAt = 0;
  let settled;
  let lastStatus;
  let lastClickAt = 0;
  let interval;

  function isNbaRow(row) {
    const header = row.closest('.events-container__group')?.previousElementSibling;
    return header?.classList.contains('events-container__group--header')
      && header.querySelector('img')?.getAttribute('alt') === 'basketbol'
      && nbaLabels.has(text(header).toLocaleLowerCase('tr-TR'));
  }

  function report(status, snapshot) {
    const key = status + (snapshot?.eventId ?? '');
    if (lastStatus === key) return;
    lastStatus = key;
    const detail = snapshot && { eventId: snapshot.eventId, sourceUrl: snapshot.sourceUrl, teams: snapshot.teams };
    void chrome.runtime.sendMessage({ type: 'pilot-tab-status', status, detail }).catch(() => {
      if (lastStatus === key) lastStatus = undefined;
    });
  }

  function discover() {
    const matches = [...document.querySelectorAll(rowSelector)].filter(visible)
      .map(row => ({ row, link: row.querySelector(teamSelector) }))
      .filter(({ link }) => link && visible(link)
        && core.sameTeams(job, (link.getAttribute('title') || '').trim().split(/\s+-\s+/)));
    const verified = matches.filter(({ row }) => isNbaRow(row));
    if (verified.length !== 1) {
      report(verified.length > 1 ? 'ambiguous' : matches.length ? 'league-unknown' : 'not-listed');
      return;
    }
    if (Date.now() - lastClickAt < 10_000) return;
    lastClickAt = Date.now();
    report('opening');
    verified[0].link.click();
  }

  async function read() {
    queued = false;
    if (!job) return;
    if (writing) { dirty = true; return; }
    const current = core.page(location.href);
    if (!current) return;
    if (/\b40319\b/.test(document.body.textContent)) { report('blocked'); return; }
    if (current.kind === 'listing') { discover(); return; }
    const snapshot = globalThis.BilyonerPilotParser.readSnapshot(document, location.href);
    if (!snapshot) { report('detail-loading'); return; }
    if (!core.sameTeams(job, snapshot.teams) || (job.eventId && job.eventId !== snapshot.eventId)) {
      report('identity-mismatch');
      return;
    }
    if (!core.halftimeClock(snapshot.clock)) {
      report(/^3Ç/i.test(snapshot.clock ?? '') ? 'second-half' : 'watching', snapshot);
      return;
    }
    const upload = core.forUpload(snapshot);
    if (!upload) {
      report('markets-unavailable', snapshot);
      return;
    }
    const key = core.fingerprint(upload);
    const at = Date.now();
    if (key === settled || (key === lastSent && at - lastSentAt < 15_000)) return;
    writing = true;
    try {
      const reply = await chrome.runtime.sendMessage({
        type: 'pilot-capture', snapshot: { ...snapshot, observedAtUtc: new Date(at).toISOString() },
      });
      if (reply?.accepted) {
        lastSent = key;
        lastSentAt = at;
        if (reply.settled) settled = key;
        lastStatus = 'halftime';
      }
    } catch { /* The next observed update can retry a lost extension message. */ }
    finally {
      writing = false;
      if (dirty) { dirty = false; schedule(); }
    }
  }

  function schedule() {
    if (!job || queued) return;
    queued = true;
    queueMicrotask(read);
  }

  const observer = new MutationObserver(schedule);
  function attach(next) {
    if (job?.nbaGameId !== next?.nbaGameId) {
      lastSent = undefined;
      lastSentAt = 0;
      settled = undefined;
      lastStatus = undefined;
      lastClickAt = 0;
      observer.disconnect();
      clearInterval(interval);
      if (next) observer.observe(document.body, {
        subtree: true, childList: true, characterData: true, attributes: true,
        attributeFilter: ['class', 'disabled', 'aria-disabled', 'hidden', 'title'],
      });
      if (next) interval = setInterval(schedule, 15_000);
    }
    job = next;
    schedule();
  }

  chrome.runtime.onMessage.addListener((message, sender) => {
    if (sender.id === chrome.runtime.id && message?.type === 'pilot-watch') attach(message.job);
  });
  void chrome.runtime.sendMessage({ type: 'pilot-attach' }).then(reply => attach(reply?.job)).catch(() => {});
  window.addEventListener('pageshow', schedule);
})();
