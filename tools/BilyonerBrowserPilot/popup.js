const stateKey = 'bilyonerPilot';
const status = document.querySelector('#status');
const error = document.querySelector('#error');
const workerError = document.querySelector('#worker-error');
const apiKey = document.querySelector('#api-key');
const pairing = document.querySelector('#pairing');
const pair = document.querySelector('#pair');
const download = document.querySelector('#export');
const jobs = document.querySelector('#jobs');
const labels = {
  waiting: 'Başlangıç saati bekleniyor',
  'not-listed': 'Bilyoner bülteninde aranıyor',
  ambiguous: 'Birden fazla NBA eşleşmesi var',
  'league-unknown': 'Satırın NBA ligi doğrulanamadı',
  opening: 'Bilyoner maç detayı açılıyor',
  blocked: 'Bilyoner erişimi reddedildi',
  'detail-loading': 'Maç detayı yükleniyor',
  'identity-mismatch': 'Maç detayındaki takımlar eşleşmedi',
  watching: 'Devre bekleniyor',
  'markets-unavailable': 'Devrede marketler görünmüyor',
  halftime: 'Devre oranları okundu',
  'second-half': 'İkinci yarı başladı',
  expired: 'İzleme süresi doldu',
};
const time = new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', hour: '2-digit', minute: '2-digit', second: '2-digit' });
let state;
let hasKey = false;
let busy = false;

function renderControls() {
  apiKey.disabled = busy;
  pair.disabled = busy || (!hasKey && apiKey.value.trim().length < 32);
  download.disabled = !state?.snapshots?.length && !state?.outbox?.length;
}

function render(value) {
  state = value;
  workerError.textContent = state.error ?? '';
  const connected = hasKey && state.lastWorkAt && Date.now() - state.lastWorkAt <= 60_000;
  const tracking = state.controlFailed ? 'Bağlantı kesildi' : !connected ? 'Bağlantı bekleniyor'
    : state.enabled ? 'İzleme açık' : 'İzleme kapalı';
  status.textContent = [tracking, `${state.saved ?? 0} iletildi`, `${state.outbox?.length ?? 0} bekliyor`,
    `${state.rejected ?? 0} reddedildi`, ...(state.dropped ? [`${state.dropped} sınırı aştı`] : [])].join(' · ');
  jobs.replaceChildren(...(state.jobs ?? []).map(job => {
    const li = document.createElement('li');
    const name = document.createElement('strong');
    name.textContent = `${job.awayTeam} – ${job.homeTeam}`;
    const message = [labels[job.status] ?? labels.waiting,
      job.lastSnapshotAt && `${time.format(new Date(job.lastSnapshotAt))} TSİ`,
      job.saved && `${job.saved} iletildi`, job.error].filter(Boolean).join(' · ');
    li.append(name, document.createElement('br'), message);
    return li;
  }));
  renderControls();
}

async function command(message) {
  busy = true;
  error.textContent = '';
  renderControls();
  try {
    const reply = await chrome.runtime.sendMessage(message);
    if (!reply?.accepted) throw new Error(reply?.error || 'İşlem tamamlanamadı.');
    return reply;
  } catch (failure) {
    error.textContent = failure.message;
    return null;
  } finally {
    busy = false;
    renderControls();
  }
}

function setPaired(paired) {
  hasKey = paired;
  apiKey.placeholder = hasKey ? 'Kayıtlı anahtar' : '';
}

void command({ type: 'pilot-state' }).then(reply => {
  if (!reply) return;
  setPaired(reply.hasKey);
  render(reply.state);
});
chrome.storage.onChanged.addListener((changes, area) => {
  if (area === 'local' && changes[stateKey]?.newValue) render(changes[stateKey].newValue);
});

apiKey.addEventListener('input', renderControls);
pairing.addEventListener('submit', async event => {
  event.preventDefault();
  if (pair.disabled) return;
  const reply = await command({ type: 'pilot-pair', apiKey: apiKey.value });
  if (!reply) return;
  setPaired(true);
  apiKey.value = '';
  if (state) render(state);
});

download.addEventListener('click', () => {
  const body = JSON.stringify({
    source: 'bilyoner_browser_pilot', dropped: state.dropped, snapshots: state.snapshots, pending: state.outbox,
  }, null, 2);
  const url = URL.createObjectURL(new Blob([body], { type: 'application/json' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = 'bilyoner-oran-pilotu.json';
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
});
