const test = require('node:test');
const assert = require('node:assert');
const { wait, pluginPage } = require('./helpers');

const PAGE = 'src/Jellyfin.Plugin.SeasonBadge/Configuration/configPage.html';

test('settings load and save round-trip', async () => {
  const state = {
    config: {
      ShowOnSeasons: true, ShowOnSeries: false, IncludeSpecials: true, HideComplete: false,
      HighlightMissingEpisodes: true, Position: 'bottom-left', CompleteColor: '#00ff00', IncompleteColor: '#ff0000',
      ExcludedLibraryIds: ['lib2'], ExcludedSeriesIds: ['s9']
    }
  };
  const api = {
    getCurrentUserId: () => 'user',
    getUrl: (p) => p,
    getJSON: async () => ({ missingEpisodes: 0 }),
    getVirtualFolders: async () => [
      { ItemId: 'lib1', Name: 'Shows', CollectionType: 'tvshows' },
      { ItemId: 'lib2', Name: 'Anime', CollectionType: 'tvshows' },
      { ItemId: 'lib3', Name: 'Movies', CollectionType: 'movies' }
    ],
    getItems: async () => ({ Items: [{ Id: 's9', Name: 'Glass Orchard', ProductionYear: 1998 }] }),
    getPluginConfiguration: async () => JSON.parse(JSON.stringify(state.config)),
    updatePluginConfiguration: async (id, c) => { state.config = c; return {}; }
  };
  const { w, d } = pluginPage(PAGE, api);
  await wait(200);

  assert.strictEqual(d.querySelector('#sbShowOnSeries').checked, false);
  assert.strictEqual(d.querySelector('#sbPosition').value, 'bottom-left');
  const libs = [...d.querySelectorAll('.sbLibrary')].map((i) => `${i.dataset.id}:${i.checked}`);
  assert.deepStrictEqual(libs, ['lib1:true', 'lib2:false']);
  assert.match(d.querySelector('#sbExcludedSeries').textContent, /Glass Orchard \(1998\)/);
  assert.notStrictEqual(d.querySelector('#sbHealthWarning').style.display, 'none');

  d.querySelector('#sbShowOnSeries').checked = true;
  d.querySelector('.sbLibrary[data-id="lib2"]').checked = true;
  d.querySelector('#seasonBadgeConfigForm').dispatchEvent(new w.Event('submit', { cancelable: true }));
  await wait(50);
  assert.strictEqual(state.config.ShowOnSeries, true);
  assert.deepStrictEqual(Array.from(state.config.ExcludedLibraryIds), []);
  assert.deepStrictEqual(Array.from(state.config.ExcludedSeriesIds), ['s9']);
});

test('normalizes GUID casing/dashes and preserves excluded series if lookup fails', async () => {
  const state = {
    config: {
      ShowOnSeasons: true, ShowOnSeries: true, IncludeSpecials: false, HideComplete: false,
      HighlightMissingEpisodes: true, Position: 'top-left', CompleteColor: '#2e7d32', IncompleteColor: '#c62828',
      ExcludedLibraryIds: ['LIB-2'], ExcludedSeriesIds: ['A1B2-C3']
    }
  };
  const api = {
    getCurrentUserId: () => 'user',
    getUrl: (p) => p,
    getJSON: async () => ({ missingEpisodes: 5 }),
    getVirtualFolders: async () => [
      { ItemId: 'lib2', Name: 'Anime', CollectionType: 'tvshows' }
    ],
    getItems: async () => { throw new Error('network error'); },
    getPluginConfiguration: async () => JSON.parse(JSON.stringify(state.config)),
    updatePluginConfiguration: async (id, c) => { state.config = c; return {}; }
  };
  const origError = console.error;
  console.error = () => {};
  try {
    const { w, d } = pluginPage(PAGE, api);
    await wait(200);
    assert.strictEqual(d.querySelector('.sbLibrary[data-id="lib2"]').checked, false);
    assert.match(d.querySelector('#sbExcludedSeries').textContent, /Unknown series \(A1B2-C3\)/);
    d.querySelector('#seasonBadgeConfigForm').dispatchEvent(new w.Event('submit', { cancelable: true }));
    await wait(50);
    assert.deepStrictEqual(Array.from(state.config.ExcludedSeriesIds), ['A1B2-C3']);
  } finally {
    console.error = origError;
  }
});

test('grace period and Sonarr settings round-trip, connection test posts the form values', async () => {
  const state = {
    config: {
      ShowOnSeasons: true, ShowOnSeries: true, IncludeSpecials: false, HideComplete: false,
      HighlightMissingEpisodes: true, Position: 'top-left', CompleteColor: '#2e7d32', IncompleteColor: '#c62828',
      ExcludedLibraryIds: [], ExcludedSeriesIds: [], GraceDays: 0, SonarrUrl: '', SonarrApiKey: ''
    }
  };
  const ajaxLog = [];
  const api = {
    getCurrentUserId: () => 'user',
    getUrl: (p) => p,
    getJSON: async () => ({ missingEpisodes: 3 }),
    getVirtualFolders: async () => [],
    getItems: async () => ({ Items: [] }),
    ajax: async (opts) => { ajaxLog.push(opts); return { ok: true, message: 'Connected to Sonarr 4.0.' }; },
    getPluginConfiguration: async () => JSON.parse(JSON.stringify(state.config)),
    updatePluginConfiguration: async (id, c) => { state.config = c; return {}; }
  };
  const { w, d } = pluginPage(PAGE, api);
  await wait(200);
  assert.strictEqual(d.querySelector('#sbGraceDays').value, '0');

  d.querySelector('#sbSonarrUrl').value = ' http://nas:8989 ';
  d.querySelector('#sbSonarrApiKey').value = 'abc';
  d.querySelector('#sbSonarrTest').click();
  await wait(50);
  assert.deepStrictEqual(JSON.parse(ajaxLog[0].data), { url: 'http://nas:8989', apiKey: 'abc' });
  assert.strictEqual(d.querySelector('#sbSonarrStatus').textContent, 'Connected to Sonarr 4.0.');

  d.querySelector('#sbGraceDays').value = '99';
  d.querySelector('#seasonBadgeConfigForm').dispatchEvent(new w.Event('submit', { cancelable: true }));
  await wait(50);
  assert.strictEqual(state.config.GraceDays, 30);
  assert.strictEqual(state.config.SonarrUrl, 'http://nas:8989');
  assert.strictEqual(state.config.SonarrApiKey, 'abc');
});
