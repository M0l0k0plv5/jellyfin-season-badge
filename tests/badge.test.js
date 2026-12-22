const test = require('node:test');
const assert = require('node:assert');
const { wait, badgePage, card, badges } = require('./helpers');

const PAST = '2000-01-01T00:00:00Z';
const FUTURE = '2999-01-01T00:00:00Z';
const cards = card('Series', 'S1') + card('Season', 'A') + card('Season', 'B');

const episodes = [
  { SeasonId: 'A', ParentIndexNumber: 1, LocationType: 'FileSystem', PremiereDate: PAST },
  { SeasonId: 'A', ParentIndexNumber: 1, LocationType: 'FileSystem', PremiereDate: PAST },
  { SeasonId: 'B', ParentIndexNumber: 2, LocationType: 'FileSystem', PremiereDate: PAST },
  { SeasonId: 'B', ParentIndexNumber: 2, LocationType: 'Virtual', PremiereDate: PAST },
  { SeasonId: 'B', ParentIndexNumber: 2, LocationType: 'Virtual', PremiereDate: FUTURE },
  { SeasonId: 'SP', ParentIndexNumber: 0, LocationType: 'Virtual', PremiereDate: PAST }
];

function scriptApi(log = [], placeholders = 1) {
  return {
    getCurrentUserId: () => 'user',
    getUrl: (p) => p,
    getJSON: async (url) => {
      log.push(url);
      if (url.startsWith('SeasonBadge')) throw new Error('404');
      if (url.endsWith('/Ancestors')) return [{ Id: 'lib-1' }];
      if (url === 'Items') return { TotalRecordCount: placeholders };
      return { Items: episodes };
    },
    getItem: async () => ({ SeriesId: 'S1' })
  };
}

test('server mode: one batched request, badges from the response', async () => {
  const log = [];
  const api = {
    getCurrentUserId: () => 'user',
    getUrl: (p, q) => p + '?' + new URLSearchParams(q),
    getJSON: async (url) => {
      log.push(url);
      return { S1: { have: 3, total: 4 }, A: { have: 2, total: 2 } };
    }
  };
  const w = badgePage(cards, { serverStats: true }, api);
  await wait();
  assert.deepStrictEqual(badges(w), ['S1=3/4', 'A=✓ 2']);
  assert.strictEqual(log.length, 1);
  assert.match(log[0], /^SeasonBadge\/Stats\?ids=S1%2CA%2CB$/);
});

test('server mode: re-rendered cards are served from the cache', async () => {
  const log = [];
  const api = {
    getCurrentUserId: () => 'user',
    getUrl: (p) => p,
    getJSON: async (url) => { log.push(url); return { A: { have: 1, total: 2 } }; }
  };
  const w = badgePage(card('Season', 'A'), { serverStats: true }, api);
  await wait();
  w.document.body.insertAdjacentHTML('beforeend', card('Season', 'A'));
  await wait(500);
  assert.strictEqual(log.length, 1);
  assert.strictEqual(badges(w).length, 2);
});

test('script mode: counts aired episodes, skips unaired and specials', async () => {
  const w = badgePage(cards, null, scriptApi());
  await wait();
  assert.deepStrictEqual(badges(w), ['S1=3/4', 'A=✓ 2', 'B=1/2']);
});

test('script mode: specials count when enabled', async () => {
  const w = badgePage(card('Series', 'S1'), { includeSpecials: true }, scriptApi());
  await wait();
  assert.deepStrictEqual(badges(w), ['S1=3/5']);
});

test('falls back to script mode when the server endpoint fails', async () => {
  const w = badgePage(cards, { serverStats: true }, scriptApi());
  await wait();
  assert.deepStrictEqual(badges(w), ['S1=3/4', 'A=✓ 2', 'B=1/2']);
});

test('excluded series and libraries get no badge', async () => {
  let w = badgePage(cards, { excludedSeriesIds: ['s1'] }, scriptApi());
  await wait();
  assert.deepStrictEqual(badges(w), []);
  w = badgePage(cards, { excludedLibraryIds: ['LIB1'] }, scriptApi());
  await wait();
  assert.deepStrictEqual(badges(w), []);
});

test('hideComplete only shows incomplete badges', async () => {
  const w = badgePage(cards, { hideComplete: true }, scriptApi());
  await wait();
  assert.deepStrictEqual(badges(w), ['S1=3/4', 'B=1/2']);
});

test('badge position and colors follow the config', async () => {
  const w = badgePage(card('Season', 'B'), { position: 'bottom-right', incompleteColor: '#123456' }, scriptApi());
  await wait();
  const b = w.document.querySelector('.season-complete-badge');
  assert.strictEqual(b.style.bottom, '0.4em');
  assert.strictEqual(b.style.right, '0.4em');
  assert.strictEqual(b.style.background, 'rgb(18, 52, 86)');
});

test('missing-episode highlight style is only added when enabled', async () => {
  let w = badgePage('', { highlightMissing: true }, scriptApi());
  assert.match(w.document.head.innerHTML, /missingIndicator/);
  w = badgePage('', { highlightMissing: false }, scriptApi());
  assert.doesNotMatch(w.document.head.innerHTML, /missingIndicator/);
});

// jsdom has no layout engine, so rectangles are faked: elements carry data-rect="left,top,width,height",
// the badge is 40x20 and placed by its top/bottom offset (".4em" counts as 6px).
function fakeLayout(w) {
  const rect = (l, t, wd, h) => ({ left: l, top: t, width: wd, height: h, right: l + wd, bottom: t + h });
  w.Element.prototype.getBoundingClientRect = function () {
    if (this.classList.contains('season-complete-badge')) {
      const host = this.parentElement.getBoundingClientRect();
      const off = (v) => (v && v.endsWith('px') ? parseFloat(v) : 6);
      return this.dataset.v === 'top'
        ? rect(host.left + 6, host.top + off(this.style.top), 40, 20)
        : rect(host.left + 6, host.bottom - off(this.style.bottom) - 20, 40, 20);
    }
    const r = (this.dataset.rect || '0,0,0,0').split(',').map(Number);
    return rect(...r);
  };
}

const taggedCard = (id) =>
  `<div class="card" data-type="Season" data-id="${id}"><div class="cardImageContainer" data-rect="0,0,200,300">` +
  '<div class="quality-tags" style="position:absolute" data-rect="4,4,60,40"></div></div></div>';

test('badge moves below overlays from other plugins', async () => {
  const api = { getCurrentUserId: () => 'u', getUrl: (p) => p, getJSON: async () => ({ B: { have: 1, total: 2 } }) };
  const w = badgePage('', { serverStats: true }, api);
  fakeLayout(w);
  w.document.body.insertAdjacentHTML('beforeend', taggedCard('B'));
  await wait(500);
  const b = w.document.querySelector('.season-complete-badge');
  assert.strictEqual(b.style.top, '48px');
});

test('badge stays put when its corner is free', async () => {
  const api = { getCurrentUserId: () => 'u', getUrl: (p) => p, getJSON: async () => ({ B: { have: 1, total: 2 } }) };
  const w = badgePage('', { serverStats: true, position: 'bottom-left' }, api);
  fakeLayout(w);
  w.document.body.insertAdjacentHTML('beforeend', taggedCard('B'));
  await wait(500);
  const b = w.document.querySelector('.season-complete-badge');
  assert.strictEqual(b.style.bottom, '0.4em');
});

test('badge moves when another plugin adds tags later', async () => {
  const api = { getCurrentUserId: () => 'u', getUrl: (p) => p, getJSON: async () => ({ B: { have: 1, total: 2 } }) };
  const w = badgePage('', { serverStats: true }, api);
  fakeLayout(w);
  w.document.body.insertAdjacentHTML('beforeend',
    '<div class="card" data-type="Season" data-id="B"><div class="cardImageContainer" data-rect="0,0,200,300"></div></div>');
  await wait(500);
  const b = w.document.querySelector('.season-complete-badge');
  assert.strictEqual(b.style.top, '0.4em');
  w.document.querySelector('.cardImageContainer').insertAdjacentHTML('beforeend',
    '<div style="position:absolute" data-rect="4,4,60,40"></div>');
  await wait(500);
  assert.strictEqual(b.style.top, '48px');
});

test('invalid color values fall back to defaults and cannot inject CSS', async () => {
  const api = { getCurrentUserId: () => 'u', getUrl: (p) => p, getJSON: async () => ({ B: { have: 1, total: 2 } }) };
  const w = badgePage(card('Season', 'B'), {
    serverStats: true,
    highlightMissing: true,
    incompleteColor: '#c62828}body{display:none}/*',
    completeColor: 'red;background:url(evil)'
  }, api);
  await wait();
  assert.doesNotMatch(w.document.head.innerHTML, /display:none/);
  assert.match(w.document.head.innerHTML, /--sb-missing:#c62828/);
  const b = w.document.querySelector('.season-complete-badge');
  assert.strictEqual(b.style.background, 'rgb(198, 40, 40)');
});

test('transient non-404 server error does not permanently disable serverStats', async () => {
  let serverCalls = 0;
  const api = {
    getCurrentUserId: () => 'u',
    getUrl: (p) => p,
    getJSON: async (url) => {
      if (url.startsWith('SeasonBadge')) {
        serverCalls++;
        if (serverCalls === 1) throw new Error('502 Bad Gateway');
        return { B: { have: 1, total: 2 } };
      }
      return { Items: episodes, TotalRecordCount: episodes.length };
    },
    getItem: async () => ({ SeriesId: 'S1' })
  };
  const w = badgePage(card('Season', 'A'), { serverStats: true }, api);
  await wait();
  assert.deepStrictEqual(badges(w), ['A=✓ 2']);
  w.document.body.insertAdjacentHTML('beforeend', card('Season', 'B'));
  await wait(500);
  assert.strictEqual(serverCalls, 2);
  assert.deepStrictEqual(badges(w), ['A=✓ 2', 'B=1/2']);
});

test('hidden card dodges once it gets layout', async () => {
  const api = { getCurrentUserId: () => 'u', getUrl: (p) => p, getJSON: async () => ({ B: { have: 1, total: 2 } }) };
  const w = badgePage('', { serverStats: true }, api);
  fakeLayout(w);
  w.document.body.insertAdjacentHTML('beforeend',
    '<div class="card" data-type="Season" data-id="B"><div class="cardImageContainer" data-rect="0,0,0,0">' +
    '<div class="quality-tags" style="position:absolute" data-rect="4,4,60,40"></div></div></div>');
  await wait(500);
  const b = w.document.querySelector('.season-complete-badge');
  assert.strictEqual(b.style.top, '0.4em');
  w.document.querySelector('.cardImageContainer').dataset.rect = '0,0,200,300';
  w.document.body.insertAdjacentHTML('beforeend', '<span></span>');
  await wait(500);
  assert.strictEqual(b.style.top, '48px');
});

test('cache is scoped per user in SPA sessions', async () => {
  let currentUser = 'user-1';
  const api = {
    getCurrentUserId: () => currentUser,
    getUrl: (p) => p,
    getJSON: async () => (currentUser === 'user-1' ? { A: { have: 1, total: 2 } } : { A: { have: 2, total: 2 } })
  };
  const w = badgePage(card('Season', 'A'), { serverStats: true }, api);
  await wait();
  assert.deepStrictEqual(badges(w), ['A=1/2']);
  currentUser = 'user-2';
  w.document.body.innerHTML = card('Season', 'A');
  await wait(500);
  assert.deepStrictEqual(badges(w), ['A=✓ 2']);
});

const daysAgo = (n) => new Date(Date.now() - n * 86400000).toISOString();

function episodesApi(items) {
  return {
    getCurrentUserId: () => 'user',
    getUrl: (p) => p,
    getJSON: async (url) => (url.endsWith('/Ancestors') ? [] : { Items: items, TotalRecordCount: items.length }),
    getItem: async () => ({ SeriesId: 'S1' })
  };
}

test('script mode: recently aired episodes stay within the grace period', async () => {
  const items = [
    { SeasonId: 'A', ParentIndexNumber: 1, IndexNumber: 1, LocationType: 'FileSystem', PremiereDate: daysAgo(30) },
    { SeasonId: 'A', ParentIndexNumber: 1, IndexNumber: 2, LocationType: 'Virtual', PremiereDate: daysAgo(1) },
    { SeasonId: 'A', ParentIndexNumber: 1, IndexNumber: 3, LocationType: 'Virtual', PremiereDate: daysAgo(5) }
  ];
  let w = badgePage(card('Season', 'A'), null, episodesApi(items));
  await wait();
  assert.deepStrictEqual(badges(w), ['A=1/2'], 'default grace period of 2 days');
  w = badgePage(card('Season', 'A'), { graceDays: 0 }, episodesApi(items));
  await wait();
  assert.deepStrictEqual(badges(w), ['A=1/3']);
});

test('script mode: multi-episode files count every episode they contain', async () => {
  const items = [
    { SeasonId: 'A', ParentIndexNumber: 1, IndexNumber: 1, IndexNumberEnd: 2, LocationType: 'FileSystem', PremiereDate: PAST },
    { SeasonId: 'A', ParentIndexNumber: 1, IndexNumber: 2, LocationType: 'Virtual', PremiereDate: PAST },
    { SeasonId: 'A', ParentIndexNumber: 1, IndexNumber: 3, LocationType: 'FileSystem', PremiereDate: PAST }
  ];
  const w = badgePage(card('Season', 'A'), null, episodesApi(items));
  await wait();
  assert.deepStrictEqual(badges(w), ['A=✓ 3']);
});

function liveApi(state, log = []) {
  return {
    getCurrentUserId: () => 'u',
    getUrl: (p) => p,
    getJSON: async (url) => {
      log.push(url);
      if (url === 'SeasonBadge/Config') {
        if (state.configError) throw new Error('500');
        return state.config;
      }
      return { B: { have: 1, total: 2 }, A: { have: 2, total: 2 } };
    }
  };
}

test('live config: server settings override the injected ones before the first badge', async () => {
  const state = { config: { position: 'bottom-right', hideComplete: true } };
  const log = [];
  const w = badgePage(card('Season', 'A') + card('Season', 'B'),
    { serverStats: true, liveConfig: true, position: 'top-left' }, liveApi(state, log));
  await wait();
  assert.deepStrictEqual(badges(w), ['B=1/2']);
  const b = w.document.querySelector('.season-complete-badge');
  assert.strictEqual(b.style.bottom, '0.4em');
  assert.strictEqual(b.style.right, '0.4em');
  assert.strictEqual(log[0], 'SeasonBadge/Config');
});

test('live config: changed settings redraw existing badges', async () => {
  const state = { config: { incompleteColor: '#123456' } };
  const w = badgePage(card('Season', 'B'), { serverStats: true, liveConfig: true }, liveApi(state));
  await wait();
  assert.strictEqual(w.document.querySelector('.season-complete-badge').style.background, 'rgb(18, 52, 86)');

  state.config = { incompleteColor: '#abcdef', highlightMissing: false };
  // Pretend the config TTL ran out
  const realNow = Date.now;
  w.Date.now = () => realNow() + 60000;
  w.document.body.insertAdjacentHTML('beforeend', '<span></span>');
  await wait(600);
  const badge = w.document.querySelector('.season-complete-badge');
  assert.strictEqual(badge.style.background, 'rgb(171, 205, 239)');
  assert.strictEqual(w.document.querySelectorAll('.season-complete-badge').length, 1);
  assert.doesNotMatch(w.document.head.innerHTML, /missingIndicator/);
});

test('live config: unreachable endpoint keeps the injected settings', async () => {
  const w = badgePage(card('Season', 'B'),
    { serverStats: true, liveConfig: true, position: 'bottom-left' }, liveApi({ configError: true }));
  await wait();
  assert.strictEqual(w.document.querySelector('.season-complete-badge').style.bottom, '0.4em');
});

test('live config: invalid values from the server are sanitized', async () => {
  const state = { config: { incompleteColor: 'red;}body{display:none', graceDays: 'abc', excludedSeriesIds: 'x' } };
  const w = badgePage(card('Season', 'B'), { serverStats: true, liveConfig: true, highlightMissing: true }, liveApi(state));
  await wait();
  assert.doesNotMatch(w.document.head.innerHTML, /display:none/);
  assert.strictEqual(w.document.querySelector('.season-complete-badge').style.background, 'rgb(198, 40, 40)');
});

test('script mode: no complete badge when the server has no placeholders at all', async () => {
  const w = badgePage(cards, null, scriptApi([], 0));
  await wait();
  assert.deepStrictEqual(badges(w), ['S1=3/4', 'B=1/2']);
});
