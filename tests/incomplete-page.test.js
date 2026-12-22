const test = require('node:test');
const assert = require('node:assert');
const { wait, pluginPage } = require('./helpers');

const PAGE = 'src/Jellyfin.Plugin.SeasonBadge/Configuration/incompletePage.html';

const data = [
  {
    id: 'a1', name: 'Pale Meadow', year: 2005, have: 90, total: 101, status: 'Continuing',
    seasons: [{ id: 's3', name: 'Season 3', index: 3, have: 5, total: 10 }],
    missing: [
      { id: 'e1', season: 3, episode: 6, name: 'The Wedding', airDate: '2007-02-01' },
      { id: 'e2', season: 3, episode: 7, name: 'Quote "Test", ok', airDate: null }
    ]
  },
  {
    id: 'b2', name: 'Night Harbor', year: 1999, have: 80, total: 86, status: 'Ended',
    seasons: [{ id: 's2', name: 'Season 2', index: 2, have: 7, total: 13 }],
    missing: [{ id: 'e3', season: 2, episode: 4, name: 'The Lighthouse', airDate: '2000-02-06' }]
  }
];

function api(state, ajaxLog = []) {
  return {
    getUrl: (p) => p,
    ajax: async (opts) => {
      ajaxLog.push(opts);
      return { ok: true, message: 'Sonarr is searching for 2 episodes.', queued: 2, unmatched: 0 };
    },
    getJSON: async (url) => (url.endsWith('Incomplete') ? JSON.parse(JSON.stringify(data)) : { libraries: state.libraries || [] }),
    getPluginConfiguration: async () => state.config,
    updatePluginConfiguration: async (id, c) => { state.config = c; return {}; }
  };
}

const rowTitles = (d) => [...d.querySelectorAll('#sbList > div')].map((r) => r.querySelector('a').textContent);

test('lists series, sorted by most missing, with summary', async () => {
  const state = { config: { ExcludedSeriesIds: [] } };
  const { d } = pluginPage(PAGE, api(state));
  await wait(200);
  assert.deepStrictEqual(rowTitles(d), ['Pale Meadow (2005)', 'Night Harbor (1999)']);
  assert.match(d.querySelector('#sbSummary').textContent, /^2 series with missing episodes, 17 episodes missing/);
});

test('sorting and filtering', async () => {
  const state = { config: {} };
  const { w, d } = pluginPage(PAGE, api(state));
  await wait(200);
  d.querySelector('#sbSort').value = 'name';
  d.querySelector('#sbSort').dispatchEvent(new w.Event('change'));
  assert.deepStrictEqual(rowTitles(d), ['Night Harbor (1999)', 'Pale Meadow (2005)']);
  d.querySelector('#sbFilter').value = 'harb';
  d.querySelector('#sbFilter').dispatchEvent(new w.Event('input'));
  assert.deepStrictEqual(rowTitles(d), ['Night Harbor (1999)']);
});

test('missing episodes expand with SxxEyy labels', async () => {
  const { d } = pluginPage(PAGE, api({ config: {} }));
  await wait(200);
  const row = d.querySelector('#sbList > div');
  const toggle = [...row.querySelectorAll('a')].find((a) => a.textContent.startsWith('Show 2 missing'));
  assert.ok(toggle, 'toggle link exists');
  toggle.click();
  assert.match(toggle.textContent, /^Hide 2 missing episodes$/);
  const lines = [...row.querySelectorAll('a[href^="#/details?id=e"]')].map((a) => a.textContent);
  assert.deepStrictEqual(lines, ['S03E06 - The Wedding (2007-02-01)', 'S03E07 - Quote "Test", ok']);
});

test('CSV export escapes quotes and commas', async () => {
  const { w, d } = pluginPage(PAGE, api({ config: {} }));
  await wait(200);
  let csv = null;
  w.URL.createObjectURL = (blob) => {
    const reader = new w.FileReader();
    reader.onload = () => { csv = reader.result.replace(/^\ufeff/, ''); };
    reader.readAsText(blob);
    return 'blob:x';
  };
  w.URL.revokeObjectURL = () => {};
  d.querySelector('#sbExport').click();
  await wait(50);
  assert.strictEqual(csv.split('\r\n')[0], 'Series,Year,Season,Episode,Title,Air date');
  assert.ok(csv.includes('Pale Meadow,2005,3,7,"Quote ""Test"", ok",'));
  assert.ok(csv.includes('Night Harbor,1999,2,4,The Lighthouse,2000-02-06'));
});

test('ignore adds the series to the exclusion list', async () => {
  const state = { config: { ExcludedSeriesIds: ['x'] } };
  const { d } = pluginPage(PAGE, api(state));
  await wait(200);
  [...d.querySelectorAll('#sbList button')].find((b) => b.textContent === 'Ignore').click();
  await wait(50);
  assert.deepStrictEqual(Array.from(state.config.ExcludedSeriesIds), ['x', 'a1']);
  assert.deepStrictEqual(rowTitles(d), ['Night Harbor (1999)']);
});

test('CSV export neutralizes formula injection and quotes CR characters', async () => {
  const tricky = [{
    id: 'c3', name: '=CMD()', year: 2020, have: 0, total: 2,
    seasons: [{ id: 's1', name: 'Season 1', index: 1, have: 0, total: 2 }],
    missing: [
      { id: 'e1', season: 1, episode: 1, name: '-30-', airDate: '2020-01-01' },
      { id: 'e2', season: 1, episode: 2, name: 'Line1\rLine2', airDate: null }
    ]
  }];
  const customApi = {
    getUrl: (p) => p,
    getJSON: async (url) => (url.endsWith('Incomplete') ? tricky : { libraries: [] }),
    getPluginConfiguration: async () => ({ IncompleteColor: 'not-a-color;bad:1' }),
    updatePluginConfiguration: async () => ({})
  };
  const { w, d } = pluginPage(PAGE, customApi);
  await wait(200);

  // Invalid color falls back to default red
  const barFill = d.querySelector('#sbList > div > div > div > div');
  assert.strictEqual(barFill.style.background, 'rgb(198, 40, 40)');

  let csv = null;
  w.URL.createObjectURL = (blob) => {
    const reader = new w.FileReader();
    reader.onload = () => { csv = reader.result.replace(/^\ufeff/, ''); };
    reader.readAsText(blob);
    return 'blob:x';
  };
  w.URL.revokeObjectURL = () => {};
  d.querySelector('#sbExport').click();
  await wait(50);
  assert.ok(csv.includes("'=CMD(),2020,1,1,'-30-,2020-01-01"));
  assert.ok(csv.includes('"Line1\rLine2"'));
});

test('double-clicking Copy preserves original button label', async () => {
  const { w, d } = pluginPage(PAGE, api({ config: {} }));
  await wait(200);
  w.document.execCommand = () => true;
  const btn = d.querySelector('#sbCopyAll');
  assert.strictEqual(btn.textContent, 'Copy list');
  btn.click();
  assert.strictEqual(btn.textContent, 'Copied');
  btn.click();
  assert.strictEqual(btn.textContent, 'Copied');
  await wait(1600);
  assert.strictEqual(btn.textContent, 'Copy list');
});

test('ignore deduplicates GUIDs regardless of casing or dashes', async () => {
  const state = { config: { ExcludedSeriesIds: ['A-1'] } };
  const { d } = pluginPage(PAGE, api(state));
  await wait(200);
  [...d.querySelectorAll('#sbList button')].find((b) => b.textContent === 'Ignore').click();
  await wait(50);
  assert.deepStrictEqual(Array.from(state.config.ExcludedSeriesIds), ['A-1']);
});

test('status filter and tags', async () => {
  const { w, d } = pluginPage(PAGE, api({ config: {} }));
  await wait(200);
  const tags = [...d.querySelectorAll('.sbStatusTag')].map((t) => t.textContent);
  assert.deepStrictEqual(tags, ['Continuing', 'Ended']);
  d.querySelector('#sbStatus').value = 'Ended';
  d.querySelector('#sbStatus').dispatchEvent(new w.Event('change'));
  assert.deepStrictEqual(rowTitles(d), ['Night Harbor (1999)']);
});

test('Sonarr button only appears when Sonarr is set up', async () => {
  let page = pluginPage(PAGE, api({ config: { SonarrUrl: 'http://nas:8989' } }));
  await wait(200);
  assert.strictEqual(page.d.querySelectorAll('.sbSonarr').length, 0);

  const ajaxLog = [];
  const alerts = [];
  page = pluginPage(PAGE, api({ config: { SonarrUrl: 'http://nas:8989', SonarrApiKey: 'k' } }, ajaxLog));
  page.w.Dashboard.alert = (m) => alerts.push(m);
  await wait(200);
  const buttons = page.d.querySelectorAll('.sbSonarr');
  assert.strictEqual(buttons.length, 2);
  buttons[0].click();
  await wait(50);
  assert.strictEqual(ajaxLog.length, 1);
  assert.strictEqual(ajaxLog[0].type, 'POST');
  assert.strictEqual(ajaxLog[0].url, 'SeasonBadge/Sonarr/Search');
  assert.deepStrictEqual(JSON.parse(ajaxLog[0].data), { seriesId: 'a1' });
  assert.deepStrictEqual(alerts, ['Sonarr is searching for 2 episodes.']);
  assert.strictEqual(buttons[0].textContent, 'Sent to Sonarr');
  assert.strictEqual(buttons[0].disabled, true);
});

test('says which libraries could not be checked', async () => {
  const libraries = [
    { id: 'l1', name: 'Shows', placeholders: 17, tmdbEnabled: false },
    { id: 'l2', name: 'Anime', placeholders: 0, tmdbEnabled: false },
    { id: 'l3', name: 'Without badges', placeholders: 0, tmdbEnabled: false }
  ];
  const { d } = pluginPage(PAGE, api({ config: { ExcludedLibraryIds: ['l3'] }, libraries }));
  await wait(200);
  const text = d.querySelector('#sbSummary').textContent;
  assert.match(text, /Not checked: Anime\./);
  assert.doesNotMatch(text, /Without badges/);
});
