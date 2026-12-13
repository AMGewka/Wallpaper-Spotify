/* Karaoke-style synced lyrics.
 * Wallpaper Engine has no lyrics API, so line-synced lyrics (LRC) are looked up on
 * LRCLIB (https://lrclib.net), a free public lyrics database. Only the track title and
 * artist are sent. Lines advance with the playback position; the sweep inside a line is
 * interpolated between two line timestamps (LRCLIB data is line-synced, not word-synced). */
window.Lyrics = (function () {
  'use strict';

  var API = 'https://lrclib.net/api/search';
  var box = document.getElementById('lyrics');
  var curEl = document.getElementById('lyCur');
  var nextEl = document.getElementById('lyNext');
  // The whole song in a panel beside the card, the current line lit (opened from the card).
  var listEl = document.getElementById('lpList');
  var viewEl = listEl.parentNode;
  var followBtn = document.getElementById('lpFollow');
  var rows = [], rowCur = null;
  // Follow: keep the current line in view. Off by default; scrolling by hand turns it off.
  var follow = false;
  try { follow = localStorage.getItem('cosmo.lyricsFollow') === '1'; } catch (e) { }
  var state = 'off';         // off | idle | loading | found | none
  var onState = function () {};

  var enabled = true;
  var offset = 0;            // seconds; positive = lyrics appear earlier
  var getDuration = function () { return 0; };

  var lines = null;          // [{ t, text }]
  var idx = -2;
  var key = '';
  var cache = {};
  var timer = 0, reqId = 0, swapTimer = 0;

  function parse(lrc) {
    var out = [];
    String(lrc || '').split(/\r?\n/).forEach(function (row) {
      var re = /\[(\d+):(\d+(?:[.:]\d+)?)\]/g, m, times = [], last = 0;
      while ((m = re.exec(row))) {
        times.push(parseInt(m[1], 10) * 60 + parseFloat(m[2].replace(':', '.')));
        last = re.lastIndex;
      }
      if (!times.length) return;
      var text = row.slice(last).replace(/<\d+:\d+(?:\.\d+)?>/g, '').trim();
      times.forEach(function (t) { out.push({ t: t, text: text }); });
    });
    out.sort(function (a, b) { return a.t - b.t; });
    return out.length >= 3 ? out : null;
  }

  function simplify(s) {
    return s
      .replace(/\s*[\(\[][^\)\]]*(feat|ft\.|with |remaster|version|edit|live|bonus|deluxe|mix|from )[^\)\]]*[\)\]]/ig, '')
      .replace(/\s+-\s+[^-]*(remaster|version|edit|single|live|mix)[^-]*$/i, '')
      .trim();
  }
  function norm(s) { return String(s || '').toLowerCase().replace(/[^\p{L}\p{N}]+/gu, ''); }

  function pick(items, title, dur) {
    var want = norm(title), best = null, bestScore = -1e9;
    (items || []).forEach(function (it) {
      if (!it || !it.syncedLyrics) return;
      var score = 0;
      var name = norm(it.trackName);
      if (name === want) score += 50; else if (name.indexOf(want) >= 0 || want.indexOf(name) >= 0) score += 20;
      if (dur > 0 && it.duration > 0) {
        var d = Math.abs(it.duration - dur);
        if (d > 12) return;           // a different cut: its timing would be wrong
        score -= d * 4;
      }
      if (score > bestScore) { bestScore = score; best = it; }
    });
    return best;
  }

  function query(title, artist, cb) {
    var url = API + '?track_name=' + encodeURIComponent(title) + '&artist_name=' + encodeURIComponent(artist);
    fetch(url).then(function (r) { return r.ok ? r.json() : []; }).then(cb).catch(function () { cb([]); });
  }

  function lookup(title, artist, myReq, myKey) {
    var dur = getDuration();
    function done(found) {
      if (myReq !== reqId) return;
      cache[myKey] = found;
      apply(found);
    }
    query(title, artist, function (items) {
      if (myReq !== reqId) return;
      var hit = pick(items, title, dur);
      if (hit) return done(parse(hit.syncedLyrics));
      var t2 = simplify(title);
      if (t2 && t2 !== title) {
        query(t2, artist, function (items2) {
          var hit2 = pick(items2, t2, dur);
          done(hit2 ? parse(hit2.syncedLyrics) : null);
        });
      } else done(null);
    });
  }

  function setState(s) { if (s !== state) { state = s; onState(s); } }

  function buildList() {
    listEl.textContent = '';
    rows = []; rowCur = null;
    viewEl.scrollTop = 0;
    if (typeof updateThumb === 'function') updateThumb();
    (lines || []).forEach(function (ln) {
      var el = document.createElement('div');
      el.className = ln.text ? 'lp-line' : 'lp-line lp-gap';
      el.textContent = ln.text || '\u266a';
      listEl.appendChild(el);
      rows.push(el);
    });
  }

  /* Light line i (the karaoke sweep runs over it); the list moves only while following. */
  function markRow(i) {
    if (rowCur) { rowCur.classList.remove('cur'); rowCur.style.removeProperty('--p'); }
    rowCur = i >= 0 ? rows[i] || null : null;
    if (rowCur) rowCur.classList.add('cur');
    if (follow) place(true);
  }
  /* Bring the current line to a little above the middle of the panel. */
  function place(smooth) {
    var h = viewEl.clientHeight;
    if (!h || !rowCur) return;
    var y = rowCur.offsetTop + rowCur.offsetHeight / 2 - h * 0.42;
    if (smooth && viewEl.scrollTo) viewEl.scrollTo({ top: y, behavior: 'smooth' });
    else viewEl.scrollTop = y;
  }
  function setFollow(on) {
    follow = !!on;
    followBtn.classList.toggle('on', follow);
    try { localStorage.setItem('cosmo.lyricsFollow', follow ? '1' : '0'); } catch (e) { }
    if (follow) place(true);
  }
  followBtn.classList.toggle('on', follow);
  followBtn.addEventListener('click', function () { setFollow(!follow); });

  /* Scrolling by hand: the wheel (forwarded by the host on the desktop) or the scrollbar.
     Both are done here: forwarded events do not scroll anything by themselves, and a
     native scrollbar cannot be dragged with them. */
  var barEl = document.getElementById('lpBar'), thumbEl = document.getElementById('lpThumb');
  function thumbBox() {
    var range = viewEl.scrollHeight - viewEl.clientHeight, track = barEl.clientHeight;
    var h = range > 0 ? Math.max(track * viewEl.clientHeight / viewEl.scrollHeight, Math.min(36, track)) : track;
    return { range: range, track: track, h: h, top: range > 0 ? viewEl.scrollTop / range * (track - h) : 0 };
  }
  function updateThumb() {
    var t = thumbBox();
    barEl.classList.toggle('none', t.range <= 1);
    thumbEl.style.height = Math.round(t.h) + 'px';
    thumbEl.style.transform = 'translateY(' + Math.round(t.top) + 'px)';
  }
  viewEl.addEventListener('scroll', updateThumb);
  if (window.ResizeObserver) new ResizeObserver(updateThumb).observe(viewEl);
  function scrollBy(dy) {
    viewEl.scrollTop += dy;
    if (follow) setFollow(false);
  }
  viewEl.addEventListener('wheel', function (e) {
    e.preventDefault();
    scrollBy(e.deltaY * (e.deltaMode === 1 ? 30 : 0.6));
  }, { passive: false });
  // Drag the thumb; a press on the track first brings the thumb's middle to the pointer.
  var drag = null;
  barEl.addEventListener('mousedown', function (e) {
    var t = thumbBox();
    if (t.range <= 0) return;
    var y = e.clientY - barEl.getBoundingClientRect().top;
    if (y < t.top || y > t.top + t.h) {
      viewEl.scrollTop = Math.max(0, Math.min(t.track - t.h, y - t.h / 2)) / (t.track - t.h) * t.range;
      t = thumbBox();
    }
    drag = { y: e.clientY, top: viewEl.scrollTop, k: t.range / Math.max(1, t.track - t.h) };
    barEl.classList.add('drag');
    if (follow) setFollow(false);
    e.preventDefault();
  });
  document.addEventListener('mousemove', function (e) {
    if (drag) viewEl.scrollTop = drag.top + (e.clientY - drag.y) * drag.k;
  });
  document.addEventListener('mouseup', function () { drag = null; barEl.classList.remove('drag'); });

  function apply(found) {
    lines = found || null;
    idx = -2;
    buildList();
    if (!lines) hide();
    setState(lines ? 'found' : enabled && key ? 'none' : enabled ? 'idle' : 'off');
  }

  function hide() {
    box.classList.remove('on');
  }

  function clear() {
    clearTimeout(timer);
    reqId++;
    lines = null;
    idx = -2;
    buildList();
    hide();
    setState(enabled ? 'idle' : 'off');
  }

  function setTrack(title, artist) {
    var k = (title || '') + '\n' + (artist || '');
    if (k === key) return;
    key = k;
    clear();
    if (!enabled || !title) return;
    if (cache.hasOwnProperty(k)) { apply(cache[k]); return; }
    var myReq = reqId;
    setState('loading');
    // Short delay: skips tracks the user flips past and lets the duration arrive first.
    timer = setTimeout(function () { lookup(title, artist, myReq, k); }, 900);
  }

  /* Direct injection (demo mode / tests). lineList: [{ t, text }] */
  function setLines(lineList) {
    clearTimeout(timer);
    reqId++;
    apply(lineList);
  }

  function nextText(i) {
    for (var j = i + 1; j < lines.length; j++) if (lines[j].text) return lines[j].text;
    return '';
  }

  function show(i) {
    var text = i >= 0 ? lines[i].text : '';
    clearTimeout(swapTimer);
    curEl.classList.add('swap');
    swapTimer = setTimeout(function () {
      curEl.textContent = text || '♪';
      curEl.style.setProperty('--p', '0%');
      nextEl.textContent = lines ? nextText(i) : '';        // the lyrics may have been cleared meanwhile
      curEl.classList.remove('swap');
    }, 200);
    box.classList.add('on');
  }

  function frame(pos) {
    if (!enabled || !lines) return;
    var t = pos + offset;
    var i = idx < -1 ? -1 : idx;
    if (i >= 0 && lines[i].t > t) i = -1;                 // seek backwards
    while (i + 1 < lines.length && lines[i + 1].t <= t) i++;
    if (i !== idx) { idx = i; show(i); markRow(i); }

    if (i >= 0 && lines[i].text && !curEl.classList.contains('swap')) {
      var end = i + 1 < lines.length ? lines[i + 1].t : lines[i].t + 5;
      // Sing the line over its own span, capped so a long instrumental gap does not slow the sweep.
      var span = Math.min(end - lines[i].t, Math.max(2.5, lines[i].text.length * 0.22));
      var p = Math.max(0, Math.min(1, (t - lines[i].t) / (span * 0.92)));
      curEl.style.setProperty('--p', (p * 103 - 3).toFixed(1) + '%');
      if (rowCur) rowCur.style.setProperty('--p', (p * 103 - 3).toFixed(1) + '%');
    }
    // Past the last line for a while: fade out.
    if (i === lines.length - 1 && t - lines[i].t > 12) hide();
  }

  function setEnabled(on) {
    on = !!on;
    if (on === enabled) return;
    enabled = on;
    var k = key;
    key = '';
    clear();
    if (on && k) { var parts = k.split('\n'); setTrack(parts[0], parts[1]); }
  }

  return {
    setTrack: setTrack, setLines: setLines, frame: frame, setEnabled: setEnabled,
    setOffset: function (s) { offset = Number(s) || 0; },
    state: function () { return state; },
    place: function () { place(false); },
    init: function (o) {
      if (o && o.getDuration) getDuration = o.getDuration;
      if (o && o.onState) onState = o.onState;
      state = enabled ? 'idle' : 'off';
    }
  };
})();
