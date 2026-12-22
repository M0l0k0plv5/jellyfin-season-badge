// Season Badge for Jellyfin
// Shows "✓ 13" (complete) or "11/13" (episodes missing) on season and series posters
// and highlights missing episodes in episode lists.
// Unaired episodes are ignored. Requires missing episodes to be enabled
// (metadata provider + "Display missing episodes within seasons").
// Injected by the Season Badge plugin (counts come from the server in batches).
// Can also be pasted into JavaScript Injector as is (counts are then fetched per series).
(function () {
  'use strict';

  if (window.__seasonBadgeLoaded) return;
  window.__seasonBadgeLoaded = true;

  const DEFAULT_COMPLETE_COLOR = '#2e7d32';
  const DEFAULT_INCOMPLETE_COLOR = '#c62828';
  const safeColor = function (value, fallback) {
    return typeof value === 'string' && /^#[0-9a-fA-F]{6}$/.test(value) ? value : fallback;
  };

  const DEFAULT_GRACE_DAYS = 2;
  const MAX_GRACE_DAYS = 30;
  const DAY = 86400000;

  const cfg = Object.assign({
    showOnSeasons: true,
    showOnSeries: true,
    includeSpecials: false,
    hideComplete: false,
    highlightMissing: true,
    position: 'top-left',
    completeColor: DEFAULT_COMPLETE_COLOR,
    incompleteColor: DEFAULT_INCOMPLETE_COLOR,
    graceDays: DEFAULT_GRACE_DAYS,
    excludedLibraryIds: [],
    excludedSeriesIds: [],
    serverStats: false,
    liveConfig: false
  }, window.SeasonBadgeConfig || {});

  const norm = function (id) { return String(id || '').replace(/-/g, '').toLowerCase(); };
  let excludedLibraries = new Set();
  let excludedSeries = new Set();

  const FLAG = 'data-cbadge';
  const TTL = 60000;
  const NONE_TTL = 10000; // no counts: they may come any moment, e.g. while the library is scanned
  const CONFIG_TTL = 30000;
  const BATCH = 40;
  const MAX_STATS_CACHE = 500;
  const MAX_SERIES_CACHE = 200;
  const inFlight = new WeakSet();
  // Bumped when the settings change, so scans started before the change drop their results.
  let generation = 0;

  // Settings that change what a badge looks like or what it counts
  const VISUAL_KEYS = ['showOnSeasons', 'showOnSeries', 'includeSpecials', 'hideComplete', 'highlightMissing',
    'position', 'completeColor', 'incompleteColor', 'graceDays', 'excludedLibraryIds', 'excludedSeriesIds'];

  function snapshot() {
    return JSON.stringify(VISUAL_KEYS.map(function (k) { return cfg[k]; }));
  }

  // ---- Missing episode highlight (pure CSS) ----
  let highlightStyle = null;

  function applyHighlight() {
    if (!cfg.highlightMissing) {
      if (highlightStyle) highlightStyle.remove();
      highlightStyle = null;
      return;
    }
    if (!highlightStyle) {
      highlightStyle = document.createElement('style');
      highlightStyle.className = 'season-badge-style';
      document.head.appendChild(highlightStyle);
    }
    highlightStyle.textContent =
      ':root{--sb-missing:' + cfg.incompleteColor + '}' +
      '.listItem:has(.missingIndicator){box-shadow:inset 4px 0 0 var(--sb-missing);' +
      'background:color-mix(in srgb,var(--sb-missing) 12%,transparent)}' +
      '.card:has(.missingIndicator) .cardImageContainer{outline:3px solid var(--sb-missing);outline-offset:-3px}' +
      '.missingIndicator{background:var(--sb-missing)!important}' +
      '.unairedIndicator{background:#616161!important}';
  }

  // Validates settings (they end up in CSS) and applies them.
  function applyConfig() {
    cfg.completeColor = safeColor(cfg.completeColor, DEFAULT_COMPLETE_COLOR);
    cfg.incompleteColor = safeColor(cfg.incompleteColor, DEFAULT_INCOMPLETE_COLOR);
    const grace = Math.floor(Number(cfg.graceDays));
    cfg.graceDays = isFinite(grace) ? Math.min(Math.max(grace, 0), MAX_GRACE_DAYS) : DEFAULT_GRACE_DAYS;
    if (!Array.isArray(cfg.excludedLibraryIds)) cfg.excludedLibraryIds = [];
    if (!Array.isArray(cfg.excludedSeriesIds)) cfg.excludedSeriesIds = [];
    excludedLibraries = new Set(cfg.excludedLibraryIds.map(norm));
    excludedSeries = new Set(cfg.excludedSeriesIds.map(norm));
    applyHighlight();
  }

  applyConfig();

  // ---- Badge rendering ----
  const POSITIONS = {
    'top-left': ['top', 'left'],
    'top-right': ['top', 'right'],
    'bottom-left': ['bottom', 'left'],
    'bottom-right': ['bottom', 'right']
  };

  // ---- Avoid overlays from other plugins (e.g. quality tags of Jellyfin Enhanced) ----
  function overlaps(a, b) {
    return a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
  }

  function dodge(card, badge) {
    const host = badge.parentElement;
    if (!host) return;
    const count = card.getElementsByTagName('*').length;
    if (badge.dataset.n === String(count)) return; // nothing new in this card

    const hr = host.getBoundingClientRect();
    if (!hr.width || !hr.height) return;
    badge.dataset.n = String(count);

    const side = badge.dataset.v;
    badge.style[side] = '.4em';

    const otherRects = [];
    const nodes = card.querySelectorAll('*');
    for (let j = 0; j < nodes.length; j++) {
      const el = nodes[j];
      if (el === badge || badge.contains(el) || el.contains(badge)) continue;
      const cs = getComputedStyle(el);
      if (cs.position !== 'absolute' && cs.position !== 'fixed') continue;
      if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity) === 0) continue;
      const r = el.getBoundingClientRect();
      // Ignore full-size layers like the poster image or hover overlays
      if (r.width > 0 && r.height > 0 && r.width < hr.width * 0.6 && r.height < hr.height * 0.6) {
        otherRects.push(r);
      }
    }

    if (!otherRects.length) return;

    for (let i = 0; i < 6; i++) {
      const br = badge.getBoundingClientRect();
      const hits = otherRects.filter(function (r) { return overlaps(br, r); });
      if (!hits.length) return;
      const maxOffset = Math.max(0, Math.round(hr.height - br.height - 4));
      if (side === 'top') {
        const lowest = Math.max.apply(null, hits.map(function (r) { return r.bottom; }));
        const nextTop = Math.min(Math.max(0, Math.round(lowest - hr.top + 4)), maxOffset);
        badge.style.top = nextTop + 'px';
        if (nextTop >= maxOffset) return;
      } else {
        const highest = Math.min.apply(null, hits.map(function (r) { return r.top; }));
        const nextBottom = Math.min(Math.max(0, Math.round(hr.bottom - highest + 4)), maxOffset);
        badge.style.bottom = nextBottom + 'px';
        if (nextBottom >= maxOffset) return;
      }
    }
  }

  function dodgeAll() {
    document.querySelectorAll('.season-complete-badge').forEach(function (badge) {
      const card = badge.closest('.card');
      if (card) dodge(card, badge);
    });
  }

  function addBadge(card, s) {
    if (!s || !s.total) return;
    const done = s.have >= s.total;
    if (done && cfg.hideComplete) return;
    const host = card.querySelector('.cardImageContainer') ||
                 card.querySelector('.cardScalable') || card;
    if (host.querySelector('.season-complete-badge')) return;
    const pos = POSITIONS[cfg.position] || POSITIONS['top-left'];
    const b = document.createElement('div');
    b.className = 'season-complete-badge';
    b.dataset.v = pos[0];
    b.textContent = done ? '✓ ' + s.total : s.have + '/' + s.total;
    b.title = done ? 'Complete' : (s.total - s.have) + ' episode(s) missing';
    b.style.cssText = [
      'position:absolute', pos[0] + ':.4em', pos[1] + ':.4em', 'z-index:5',
      'padding:.15em .5em', 'border-radius:.4em',
      'font-size:.8em', 'font-weight:600', 'line-height:1.4',
      'color:#fff', 'pointer-events:none'
    ].join(';');
    b.style.background = done ? cfg.completeColor : cfg.incompleteColor;
    host.appendChild(b);
    dodge(card, b);
  }

  // ---- Cache helpers ----
  function pruneMap(map, maxSize, now) {
    if (map.size < maxSize) return;
    map.forEach(function (entry, key) {
      if (now - entry.at >= TTL) map.delete(key);
    });
    if (map.size >= maxSize) map.clear();
  }

  // ---- Server mode: one request per batch of cards ----
  const statsCache = new Map(); // userId:id -> { at, value }

  function cacheKey(userId, id) { return userId + ':' + id; }

  function cached(userId, id) {
    const e = statsCache.get(cacheKey(userId, id));
    return e && Date.now() - e.at < (e.value ? TTL : NONE_TTL) ? e : null;
  }

  async function fetchServer(c, userId, ids) {
    for (let i = 0; i < ids.length; i += BATCH) {
      const chunk = ids.slice(i, i + BATCH);
      const res = await c.getJSON(c.getUrl('SeasonBadge/Stats', { ids: chunk.join(',') }));
      const now = Date.now();
      pruneMap(statsCache, MAX_STATS_CACHE, now);
      chunk.forEach(function (id) {
        statsCache.set(cacheKey(userId, id), { at: now, value: (res && res[id]) || null });
      });
    }
  }

  // ---- Script-only mode: count episodes in the browser ----
  const seriesCache = new Map(); // userId:seriesId -> { at, promise }

  async function isExcluded(c, userId, seriesId) {
    if (excludedSeries.has(norm(seriesId))) return true;
    if (!excludedLibraries.size) return false;
    const url = c.getUrl('Items/' + encodeURIComponent(seriesId) + '/Ancestors', { UserId: userId });
    const ancestors = await c.getJSON(url);
    return (ancestors || []).some(function (a) { return excludedLibraries.has(norm(a.Id)); });
  }

  async function loadSeries(c, userId, seriesId) {
    if (await isExcluded(c, userId, seriesId)) return null;
    const url = c.getUrl('Shows/' + encodeURIComponent(seriesId) + '/Episodes', {
      UserId: userId,
      Fields: 'PremiereDate',
      EnableImages: false,
      EnableUserData: false
    });
    const res = await c.getJSON(url);
    return countEpisodes(res.Items || [], Date.now());
  }

  // Mirrors EpisodeCounter.cs: placeholders count once they are past the grace period,
  // a file like S01E01-E02 counts as two episodes.
  const MAX_EPISODES_PER_FILE = 50;

  function span(ep) {
    const first = ep.IndexNumber;
    const last = ep.IndexNumberEnd;
    return typeof first === 'number' && typeof last === 'number' && last > first
      ? Math.min(last - first + 1, MAX_EPISODES_PER_FILE)
      : 1;
  }

  function episodeKey(ep, n) {
    return (typeof ep.ParentIndexNumber === 'number' ? ep.ParentIndexNumber : 'id:' + ep.SeasonId) + ':' + n;
  }

  function countEpisodes(items, now) {
    const airedBefore = now - cfg.graceDays * DAY;
    const covered = new Set();
    items.forEach(function (ep) {
      if (ep.LocationType === 'Virtual' || typeof ep.IndexNumber !== 'number') return;
      for (let n = ep.IndexNumber, k = span(ep); k > 0; n++, k--) covered.add(episodeKey(ep, n));
    });

    const seasons = new Map();
    const all = { have: 0, total: 0 };
    items.forEach(function (ep) {
      const virtual = ep.LocationType === 'Virtual';
      let weight = 1;
      if (virtual) {
        const aired = ep.PremiereDate && Date.parse(ep.PremiereDate) <= airedBefore;
        if (!aired) return;
        if (typeof ep.IndexNumber === 'number' && covered.has(episodeKey(ep, ep.IndexNumber))) return;
      } else {
        weight = span(ep);
      }
      const s = seasons.get(ep.SeasonId) || { have: 0, total: 0 };
      s.total += weight;
      if (!virtual) s.have += weight;
      seasons.set(ep.SeasonId, s);
      if (cfg.includeSpecials || ep.ParentIndexNumber !== 0) {
        all.total += weight;
        if (!virtual) all.have += weight;
      }
    });
    return { seasons: seasons, all: all };
  }

  // Without any placeholder a missing episode would go unnoticed, so "complete" would be a guess
  let placeholders = null; // { at, promise }

  function hasPlaceholders(c, userId) {
    if (placeholders && Date.now() - placeholders.at < TTL) return placeholders.promise;
    const url = c.getUrl('Items', { UserId: userId, IsMissing: true, IncludeItemTypes: 'Episode', Recursive: true, Limit: 0 });
    placeholders = {
      at: Date.now(),
      promise: c.getJSON(url).then(function (res) { return !!(res && res.TotalRecordCount); }, function () { return false; })
    };
    return placeholders.promise;
  }

  function seriesStats(c, userId, seriesId) {
    const key = cacheKey(userId, seriesId);
    const now = Date.now();
    const existing = seriesCache.get(key);
    if (existing && now - existing.at < TTL) {
      return existing.promise;
    }
    pruneMap(seriesCache, MAX_SERIES_CACHE, now);
    const entry = { at: now, promise: null };
    entry.promise = loadSeries(c, userId, seriesId).catch(function (err) {
      if (seriesCache.get(key) === entry) seriesCache.delete(key);
      throw err;
    });
    seriesCache.set(key, entry);
    return entry.promise;
  }

  async function clientStats(c, userId, card) {
    const s = await countCard(c, userId, card);
    return s && s.have >= s.total && !(await hasPlaceholders(c, userId)) ? null : s;
  }

  async function countCard(c, userId, card) {
    const id = card.getAttribute('data-id');
    if (card.getAttribute('data-type') === 'Series') {
      const s = await seriesStats(c, userId, id);
      return s && s.all;
    }
    const season = await c.getItem(userId, id);
    if (!season || !season.SeriesId) return null;
    const s = await seriesStats(c, userId, season.SeriesId);
    return s && s.seasons.get(id);
  }

  // ---- Live settings: saved changes apply without reloading the web client ----
  let configAt = 0;

  function resetBadges() {
    generation++;
    statsCache.clear();
    seriesCache.clear();
    placeholders = null;
    document.querySelectorAll('.season-complete-badge').forEach(function (b) { b.remove(); });
    document.querySelectorAll('[' + FLAG + ']').forEach(function (card) { card.removeAttribute(FLAG); });
  }

  async function refreshConfig(c) {
    if (!cfg.liveConfig || Date.now() - configAt < CONFIG_TTL) return;
    configAt = Date.now();
    let fresh;
    try {
      fresh = await c.getJSON(c.getUrl('SeasonBadge/Config'));
    } catch (e) {
      return; // keep the settings we have
    }
    if (!fresh || typeof fresh !== 'object') return;
    const before = snapshot();
    VISUAL_KEYS.forEach(function (k) {
      if (k in fresh) cfg[k] = fresh[k];
    });
    applyConfig();
    if (snapshot() !== before) resetBadges();
  }

  // ---- Scan ----
  async function scan() {
    const c = window.ApiClient;
    const userId = c && c.getCurrentUserId && c.getCurrentUserId();
    if (!userId) return;
    await refreshConfig(c);
    const gen = generation;
    dodgeAll();
    const selectors = [];
    if (cfg.showOnSeasons) selectors.push('.card[data-type="Season"][data-id]:not([' + FLAG + '])');
    if (cfg.showOnSeries) selectors.push('.card[data-type="Series"][data-id]:not([' + FLAG + '])');
    if (!selectors.length) return;
    const cards = Array.prototype.slice.call(document.querySelectorAll(selectors.join(',')))
      .filter(function (card) { return !inFlight.has(card); });
    if (!cards.length) return;
    cards.forEach(function (card) { inFlight.add(card); });

    try {
      if (cfg.serverStats) {
        try {
          const ids = cards.map(function (card) { return card.getAttribute('data-id'); })
            .filter(function (id, i, arr) { return arr.indexOf(id) === i && !cached(userId, id); });
          if (ids.length) await fetchServer(c, userId, ids);
          if (gen !== generation) return;
          cards.forEach(function (card) {
            const e = cached(userId, card.getAttribute('data-id'));
            if (e) {
              card.setAttribute(FLAG, '1');
              addBadge(card, e.value);
            }
          });
          return;
        } catch (e) {
          console.warn('[season-badge] server stats unavailable, counting in the browser', e);
          const notFound = e && (e.status === 404 || /\b404\b/.test(String(e.message || e)));
          if (notFound) cfg.serverStats = false;
        }
      }

      for (const card of cards) {
        try {
          const stats = await clientStats(c, userId, card);
          if (gen !== generation) return;
          card.setAttribute(FLAG, '1');
          addBadge(card, stats);
        } catch (e) {
          console.warn('[season-badge]', e);
        }
      }
    } finally {
      cards.forEach(function (card) { inFlight.delete(card); });
    }
  }

  let timer;
  if (document.body) {
    new MutationObserver(function () {
      clearTimeout(timer);
      timer = setTimeout(scan, 300);
    }).observe(document.body, { childList: true, subtree: true });
  }
  scan();
})();
