/* Stingray Web: the companion pages. Plain JavaScript, no build step. Everything comes from the Jellyfin and
   Stingray Server APIs on this same server, with the person's own Jellyfin sign-in (kept in this browser). */
(function () {
  'use strict';

  // ---- Basics ----------------------------------------------------------------------------------------------

  var BASE = location.pathname.replace(/\/Stingray(\/.*)?$/i, '');
  var CLIENT = 'Stingray Web';
  var VERSION = '1';
  var store = window.localStorage;
  var $ = function (sel, root) { return (root || document).querySelector(sel); };
  var state = { token: null, user: null, info: null, settings: {}, views: {} };

  function deviceId() {
    var id = store.getItem('stingray.web.device');
    if (!id) {
      id = 'web-' + Math.random().toString(36).slice(2) + Date.now().toString(36);
      store.setItem('stingray.web.device', id);
    }
    return id;
  }

  function deviceName() {
    var ua = navigator.userAgent;
    var b = /Edg\//.test(ua) ? 'Edge' : /Firefox\//.test(ua) ? 'Firefox' : /Chrome\//.test(ua) ? 'Chrome' : /Safari\//.test(ua) ? 'Safari' : 'Browser';
    return 'Stingray Web (' + b + ')';
  }

  function authHeader() {
    var q = function (s) { return String(s).replace(/"/g, ''); };
    var h = 'MediaBrowser Client="' + CLIENT + '", Device="' + q(deviceName()) + '", DeviceId="' + q(deviceId()) + '", Version="' + VERSION + '"';
    if (state.token) h += ', Token="' + q(state.token) + '"';
    return h;
  }

  function api(method, path, body) {
    var opts = { method: method, headers: { 'Authorization': authHeader() } };
    if (body !== undefined) {
      opts.headers['Content-Type'] = 'application/json';
      opts.body = typeof body === 'string' ? body : JSON.stringify(body);
    }
    return fetch(BASE + path, opts).then(function (r) {
      if (r.status === 401 && state.token) { signOut('Your sign-in has ended. Please sign in again.'); throw new Error('Signed out'); }
      var type = r.headers.get('content-type') || '';
      var read = type.indexOf('json') >= 0 ? r.json() : r.text();
      return read.then(function (data) {
        if (!r.ok) {
          var msg = (data && (data.Message || data.message || data.title)) || ('The server said ' + r.status + '.');
          var err = new Error(msg); err.status = r.status; throw err;
        }
        return data;
      }, function () { if (!r.ok) throw new Error('The server said ' + r.status + '.'); return null; });
    });
  }
  var get = function (p) { return api('GET', p); };
  var post = function (p, b) { return api('POST', p, b === undefined ? '' : b); };
  var del = function (p) { return api('DELETE', p); };

  function qs(o) {
    var parts = [];
    Object.keys(o).forEach(function (k) { if (o[k] !== undefined && o[k] !== null && o[k] !== '') parts.push(encodeURIComponent(k) + '=' + encodeURIComponent(o[k])); });
    return parts.length ? '?' + parts.join('&') : '';
  }

  // Builds elements without ever putting text in as HTML: el('div', {class: 'x'}, 'text', child, ...)
  function el(tag, attrs) {
    var node = document.createElement(tag);
    if (attrs) Object.keys(attrs).forEach(function (k) {
      var v = attrs[k];
      if (v === undefined || v === null || v === false) return;
      if (k === 'class') node.className = v;
      else if (k === 'style') node.setAttribute('style', v);
      else if (k.slice(0, 2) === 'on' && typeof v === 'function') node.addEventListener(k.slice(2), v);
      else if (k === 'text') node.textContent = v;
      else node.setAttribute(k, v === true ? '' : v);
    });
    for (var i = 2; i < arguments.length; i++) add(node, arguments[i]);
    return node;
  }
  function add(node, c) {
    if (c === undefined || c === null || c === false) return;
    if (Array.isArray(c)) { c.forEach(function (x) { add(node, x); }); return; }
    node.appendChild(typeof c === 'object' ? c : document.createTextNode(String(c)));
  }
  function clear(node) { while (node.firstChild) node.removeChild(node.firstChild); return node; }

  var toastTimer;
  function toast(text) {
    var t = $('#toast'); t.textContent = text; t.hidden = false;
    clearTimeout(toastTimer); toastTimer = setTimeout(function () { t.hidden = true; }, 3500);
  }
  function fail(e) { if (e && e.message !== 'Signed out') toast(e.message || String(e)); }

  function nid(id) { return String(id || '').replace(/-/g, '').toLowerCase(); }
  function has(feature) { return !!(state.info && (state.info.Features || []).indexOf(feature) >= 0); }

  function time(d) { return new Date(d).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }); }
  function day(d) {
    var x = new Date(d), t = new Date(); t.setHours(0, 0, 0, 0);
    var diff = Math.round((new Date(x.getFullYear(), x.getMonth(), x.getDate()) - t) / 864e5);
    if (diff === 0) return 'Today';
    if (diff === 1) return 'Tomorrow';
    return x.toLocaleDateString([], { weekday: 'long', month: 'short', day: 'numeric' });
  }
  function when(start, end) { return day(start) + ', ' + time(start) + (end ? '–' + time(end) : ''); }
  function webLink(id) { return BASE + '/web/#/details?id=' + encodeURIComponent(id); }
  // Inside Stingray's phone app, Jellyfin's player opens in the app itself (its native player); in a browser, a new tab
  var inApp = typeof window.NativeInterface !== 'undefined';
  function openItem(id) {
    if (inApp) location.href = webLink(id);
    else window.open(webLink(id), '_blank', 'noopener');
  }
  function img(id, h) { return BASE + '/Items/' + encodeURIComponent(id) + '/Images/Primary?maxHeight=' + (h || 60) + '&quality=90'; }

  // ---- Sign-in ---------------------------------------------------------------------------------------------

  function loadSaved() {
    try {
      var s = JSON.parse(store.getItem('stingray.web.session') || 'null');
      if (s && s.token && s.userId) { state.token = s.token; state.userId = s.userId; return true; }
    } catch (e) { /* none */ }
    return false;
  }

  function signedIn(auth) {
    state.token = auth.AccessToken; state.userId = auth.User.Id;
    store.setItem('stingray.web.session', JSON.stringify({ token: state.token, userId: state.userId }));
    shareSignIn(auth);
    start();
  }

  // Jellyfin's own web player (Watch in the browser, and the phone app's player) reads its sign-in from
  // 'jellyfin_credentials' on this same address: saving ours there means it doesn't ask again
  function shareSignIn(auth) {
    fetch(BASE + '/System/Info/Public').then(function (r) { return r.json(); }).then(function (info) {
      var creds = {};
      try { creds = JSON.parse(store.getItem('jellyfin_credentials') || '{}') || {}; } catch (e) { creds = {}; }
      var servers = (creds.Servers || []).filter(function (x) { return x.Id !== info.Id; });
      servers.unshift({
        Id: info.Id, Name: info.ServerName, ManualAddress: location.origin + BASE, LastConnectionMode: 2,
        UserId: auth.User.Id, AccessToken: auth.AccessToken, DateLastAccessed: Date.now()
      });
      creds.Servers = servers;
      store.setItem('jellyfin_credentials', JSON.stringify(creds));
    }).catch(function () {});
  }

  function signOut(message) {
    if (state.token) { fetch(BASE + '/Sessions/Logout', { method: 'POST', headers: { Authorization: authHeader() } }).catch(function () {}); }
    store.removeItem('stingray.web.session');
    // Signed out of Jellyfin's web player too, when it was our sign-in
    try {
      var creds = JSON.parse(store.getItem('jellyfin_credentials') || '{}') || {};
      if (creds.Servers) {
        creds.Servers.forEach(function (x) { if (x.AccessToken === state.token) { delete x.AccessToken; delete x.UserId; } });
        store.setItem('jellyfin_credentials', JSON.stringify(creds));
      }
    } catch (e) { /* none */ }
    state.token = null; state.user = null;
    $('#app').hidden = true; $('#signin').hidden = false;
    $('#signin-msg').textContent = message || '';
    $('#signin-user').focus();
  }

  function showSignIn() {
    $('#app').hidden = true; $('#signin').hidden = false;
    fetch(BASE + '/QuickConnect/Enabled').then(function (r) { return r.json(); }).then(function (on) { $('#qc-area').hidden = !on; }).catch(function () {});
    $('#signin-user').focus();
  }

  $('#signin-form').addEventListener('submit', function (ev) {
    ev.preventDefault();
    $('#signin-msg').textContent = '';
    post('/Users/AuthenticateByName', { Username: $('#signin-user').value, Pw: $('#signin-pass').value })
      .then(signedIn, function (e) { $('#signin-msg').textContent = e.status === 401 ? 'That user name and password didn\u2019t work.' : e.message; });
  });

  var qcTimer;
  $('#qc-start').addEventListener('click', function () {
    post('/QuickConnect/Initiate').then(function (r) {
      var code = $('#qc-code');
      code.hidden = false; code.textContent = r.Code;
      $('#signin-msg').textContent = 'On a device that\u2019s signed in, open Settings > Quick Connect and enter this code.';
      clearInterval(qcTimer);
      qcTimer = setInterval(function () {
        get('/QuickConnect/Connect' + qs({ secret: r.Secret })).then(function (s) {
          if (s && s.Authenticated) {
            clearInterval(qcTimer);
            post('/Users/AuthenticateWithQuickConnect', { Secret: r.Secret }).then(signedIn, fail);
          }
        }, function () { clearInterval(qcTimer); $('#signin-msg').textContent = 'That code has expired. Try again.'; });
      }, 3000);
    }, function (e) { $('#signin-msg').textContent = e.message; });
  });

  $('#signout').addEventListener('click', function () { signOut(); });

  // ---- Start -----------------------------------------------------------------------------------------------

  function start() {
    $('#signin').hidden = true;
    Promise.all([get('/Users/Me'), get('/Stingray/Info').catch(function () { return null; })]).then(function (r) {
      state.user = r[0]; state.info = r[1];
      shareSignIn({ User: { Id: state.userId }, AccessToken: state.token });
      $('#who-name').textContent = state.user.Name; $('#nav-who').textContent = state.user.Name;
      $('#app').hidden = false;
      if (!state.info) {
        clear($('#main')).appendChild(el('div', { class: 'card' }, el('h2', { text: 'Stingray Server isn\u2019t answering' }),
          el('p', { class: 'sub', text: 'This page comes with the Stingray Server plugin. Ask your server\u2019s owner to check it\u2019s installed and up to date.' })));
        return;
      }
      $('#nav-requests').hidden = !has('seerr');
      $('#nav-networks').hidden = !has('shows');
      $('#nav-guidecheck').hidden = !(has('guide-check') && state.user.Policy && state.user.Policy.IsAdministrator);
      $('#nav-control').hidden = !(has('control-room') && state.user.Policy && state.user.Policy.IsAdministrator);
      get('/Stingray/Get/Info').then(function (g) { state.getInfo = g; $('#nav-get').hidden = !(g && g.Enabled); }, function () { $('#nav-get').hidden = true; });
      return loadSettings().then(route);
    }).catch(function (e) { if (e.message !== 'Signed out') signOut(e.message); });
  }

  function loadSettings() {
    if (!has('userprefs')) { state.settings = {}; return Promise.resolve(); }
    return get('/Stingray/UserPrefs/settings').then(function (s) { state.settings = s || {}; }, function () { state.settings = {}; });
  }
  function setting(key, fallback) { var v = state.settings[key]; return v === undefined || v === null ? fallback : v; }
  function settingOn(key, fallback) { return String(setting(key, fallback ? 'true' : 'false')).toLowerCase() === 'true'; }
  function saveSettings(changes) {
    return get('/Stingray/UserPrefs/settings').then(function (s) {
      s = s || {};
      Object.keys(changes).forEach(function (k) { s[k] = changes[k]; });
      return post('/Stingray/UserPrefs/settings', s).then(function () { state.settings = s; });
    });
  }

  var VIEWS = {};
  function route() {
    var name = (location.hash.replace(/^#\/?/, '').split('?')[0]) || 'home';
    if (!VIEWS[name]) name = 'home';
    Array.prototype.forEach.call(document.querySelectorAll('#nav a'), function (a) {
      var on = a.getAttribute('data-view') === name;
      a.classList.toggle('active', on);
      if (on) $('#top-title').textContent = a.textContent;
    });
    // Each visit draws into its own area: a page still loading when another is opened then fills an area that's no
    // longer on screen, instead of drawing over the new page
    var main = el('div', { class: 'view' });
    clear($('#main')).appendChild(main);
    main.appendChild(el('p', { class: 'muted', text: 'Loading\u2026' }));
    document.title = 'Stingray';
    Promise.resolve(VIEWS[name](main)).catch(function (e) { clear(main); main.appendChild(el('p', { class: 'msg', text: e.message || String(e) })); });
  }
  window.addEventListener('hashchange', function () { if (state.token && state.user) { closeDrawer(); setMenu(false); route(); } });

  // ---- Menu button (narrow screens) ------------------------------------------------------------------------
  function setMenu(open) {
    document.body.classList.toggle('menu-open', open);
    $('#nav-shade').hidden = !open;
    $('#menu-btn').setAttribute('aria-expanded', open ? 'true' : 'false');
    if (open) { var a = $('#nav a.active') || $('#nav a'); if (a) a.focus(); }
  }
  $('#menu-btn').addEventListener('click', function () { setMenu(!document.body.classList.contains('menu-open')); });
  $('#nav-shade').addEventListener('click', function () { setMenu(false); $('#menu-btn').focus(); });
  $('#nav').addEventListener('click', function (e) { if (e.target.closest('a')) setMenu(false); });
  $('#nav-signout').addEventListener('click', function () { setMenu(false); $('#signout').click(); });
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && document.body.classList.contains('menu-open')) { setMenu(false); $('#menu-btn').focus(); } });

  // ---- Drawer and shared actions ---------------------------------------------------------------------------

  function openDrawer(content) {
    var body = clear($('#drawer-body'));
    add(body, content);
    $('#drawer').hidden = false;
    $('#drawer-close').focus();
  }
  function closeDrawer() { $('#drawer').hidden = true; }
  $('#drawer-close').addEventListener('click', closeDrawer);
  $('#drawer').addEventListener('click', function (ev) { if (ev.target.id === 'drawer') closeDrawer(); });
  document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape') closeDrawer(); });

  // The person's own Stingray TVs (in use in the last 10 minutes), for "Play on my TV"
  function myTvs() {
    if (!has('handoff')) return Promise.resolve([]);
    return get('/Stingray/Handoff/Targets').then(function (list) {
      return (list || []).filter(function (t) { return t.UserName === state.user.Name; });
    }, function () { return []; });
  }

  function playOnTv(itemId, ticks) {
    return myTvs().then(function (tvs) {
      if (!tvs.length) { toast('None of your TVs is using Stingray right now. Open Stingray on the TV first.'); return; }
      var send = function (tv) {
        return post('/Stingray/Handoff' + qs({ target: tv.DeviceId, itemId: itemId, ticks: Math.round(ticks || 0) }))
          .then(function () { toast('Sent to ' + tv.DeviceName + '.'); closeDrawer(); }, fail);
      };
      if (tvs.length === 1) return send(tvs[0]);
      openDrawer([el('h2', { id: 'drawer-title', text: 'Play on which TV?' }),
        el('div', { class: 'actions' }, tvs.map(function (tv) {
          return el('button', { onclick: function () { send(tv); } }, tv.DeviceName + (tv.Playing ? ' (playing ' + tv.Playing + ')' : ''));
        }))]);
    });
  }

  function watchButtons(itemId, ticks) {
    return [
      has('handoff') ? el('button', { class: 'primary', onclick: function () { playOnTv(itemId, ticks); } }, 'Play on my TV') : null,
      el('button', { onclick: function () { openItem(itemId); } }, inApp ? 'Watch here' : 'Watch in the browser')
    ];
  }

  // ---- Live TV data ----------------------------------------------------------------------------------------

  var live = { channels: null, at: 0, timers: null, reminders: null };

  function hiddenStuff() {
    var jobs = [
      has('userprefs') ? get('/Stingray/UserPrefs/hiddenChannels').catch(function () { return []; }) : Promise.resolve([]),
      has('locals-hidden') && !settingOn('stingray.showAllLocals', false) ? get('/Stingray/Locals/Hidden').catch(function () { return []; }) : Promise.resolve([])
    ];
    return Promise.all(jobs).then(function (r) {
      var hidden = {};
      (r[0] || []).concat(r[1] || []).forEach(function (id) { hidden[nid(id)] = true; });
      var tags = [];
      try { tags = JSON.parse(setting('stingray.hiddenTags', '[]')) || []; } catch (e) { tags = []; }
      // Jellyfin's automatic "Kids" tag (any children's programme in a channel's guide) says nothing about the channel
      tags = tags.filter(function (t) { return String(t).toLowerCase() !== 'kids'; });
      return { ids: hidden, tags: tags.map(function (t) { return String(t).toLowerCase(); }) };
    });
  }

  function loadChannels(force) {
    if (!force && live.channels && Date.now() - live.at < 120000) return Promise.resolve(live.channels);
    return Promise.all([
      get('/LiveTv/Channels' + qs({ userId: state.userId, enableUserData: true, enableImageTypes: 'Primary', imageTypeLimit: 1, fields: 'Tags', limit: 5000 })),
      hiddenStuff()
    ]).then(function (r) {
      var showAdult = settingOn('stingray.showAdult', false);
      var list = (r[0].Items || []).filter(function (c) {
        if (r[1].ids[nid(c.Id)]) return false;
        var tags = (c.Tags || []).map(function (t) { return String(t).toLowerCase(); });
        if (!showAdult && tags.indexOf('adult') >= 0) return false;
        for (var i = 0; i < tags.length; i++) if (r[1].tags.indexOf(tags[i]) >= 0) return false;
        return true;
      });
      live.channels = list; live.at = Date.now();
      return list;
    });
  }

  function loadPrograms(channels, from, to) {
    if (!channels.length) return Promise.resolve([]);
    return post('/LiveTv/Programs', {
      UserId: state.userId, ChannelIds: channels.map(function (c) { return c.Id; }),
      MinEndDate: from.toISOString(), MaxStartDate: to.toISOString(),
      EnableImages: false, EnableUserData: false, EnableTotalRecordCount: false, SortBy: ['StartDate'], Fields: ['Overview']
    }).then(function (r) { return (r && r.Items) || []; });
  }

  function loadTimers() {
    return get('/LiveTv/Timers').then(function (r) {
      var byProgram = {};
      ((r && r.Items) || []).forEach(function (t) { if (t.ProgramId && t.Status !== 'Cancelled') byProgram[nid(t.ProgramId)] = t; });
      live.timers = byProgram; return byProgram;
    }, function () { live.timers = {}; return {}; });
  }

  function loadReminders() {
    if (!has('reminders')) { live.reminders = {}; return Promise.resolve({}); }
    return get('/Stingray/Reminders').then(function (list) {
      var m = {}; (list || []).forEach(function (x) { m[nid(x.ProgramId)] = x; }); live.reminders = m; return m;
    }, function () { live.reminders = {}; return {}; });
  }

  function programDrawer(p, channel, refresh) {
    var now = Date.now(), startMs = new Date(p.StartDate).getTime(), endMs = new Date(p.EndDate).getTime();
    var onNow = startMs <= now && endMs > now;
    var timer = live.timers && live.timers[nid(p.Id)];
    var reminder = live.reminders && live.reminders[nid(p.Id)];
    var sub = [p.EpisodeTitle, p.ParentIndexNumber && p.IndexNumber ? 'S' + p.ParentIndexNumber + ' E' + p.IndexNumber : null].filter(Boolean).join(' · ');
    var actions = el('div', { class: 'actions' });
    if (onNow) add(actions, watchButtons(channel.Id, 0));
    if (timer) {
      add(actions, el('button', { onclick: function () {
        del('/LiveTv/Timers/' + encodeURIComponent(timer.Id)).then(function () { toast('Recording cancelled.'); return loadTimers(); }).then(refresh, fail);
        closeDrawer();
      } }, 'Cancel recording'));
    } else if (endMs > now) {
      add(actions, el('button', { onclick: function () {
        get('/LiveTv/Timers/Defaults' + qs({ programId: p.Id })).then(function (d) { return post('/LiveTv/Timers', d); })
          .then(function () { toast('It will be recorded.'); return loadTimers(); }).then(refresh, fail);
        closeDrawer();
      } }, 'Record'));
      if (p.IsSeries) add(actions, el('button', { onclick: function () {
        get('/LiveTv/Timers/Defaults' + qs({ programId: p.Id })).then(function (d) { return post('/LiveTv/SeriesTimers', d); })
          .then(function () { toast('Every episode will be recorded.'); return loadTimers(); }).then(refresh, fail);
        closeDrawer();
      } }, 'Record series'));
    }
    if (has('reminders') && startMs > now) {
      add(actions, reminder
        ? el('button', { onclick: function () { del('/Stingray/Reminders' + qs({ programId: nid(p.Id) })).then(function () { toast('Reminder removed.'); return loadReminders(); }).then(refresh, fail); closeDrawer(); } }, 'Remove reminder')
        : el('button', { onclick: function () { post('/Stingray/Reminders' + qs({ programId: nid(p.Id) })).then(function () { toast('Your TV will remind you when it starts.'); return loadReminders(); }).then(refresh, fail); closeDrawer(); } }, 'Remind me'));
    }
    openDrawer([
      el('h2', { id: 'drawer-title', text: p.Name }),
      sub ? el('p', { class: 'sub', text: sub }) : null,
      el('p', { class: 'sub', text: when(p.StartDate, p.EndDate) + ' · ' + (channel.ChannelNumber ? channel.ChannelNumber + ' ' : '') + channel.Name }),
      timer ? el('p', null, el('span', { class: 'badge', text: 'REC' }), ' Set to record') : null,
      reminder ? el('p', { class: 'sub', text: 'You\u2019ll be reminded when it starts.' }) : null,
      actions,
      p.Overview ? el('p', { class: 'overview', text: p.Overview }) : null
    ]);
  }

  function channelDrawer(c, refresh) {
    var fav = c.UserData && c.UserData.IsFavorite;
    openDrawer([
      el('h2', { id: 'drawer-title', text: (c.ChannelNumber ? c.ChannelNumber + '  ' : '') + c.Name }),
      el('div', { class: 'actions' },
        watchButtons(c.Id, 0),
        el('button', { onclick: function () {
          (fav ? del : post)('/Users/' + state.userId + '/FavoriteItems/' + c.Id).then(function () {
            c.UserData = c.UserData || {}; c.UserData.IsFavorite = !fav; toast(fav ? 'Removed from favourites.' : 'Added to favourites.'); refresh();
          }, fail);
          closeDrawer();
        } }, fav ? 'Remove from favourites' : 'Add to favourites'),
        has('userprefs') ? el('button', { onclick: function () {
          get('/Stingray/UserPrefs/hiddenChannels').then(function (ids) {
            ids = ids || []; if (ids.indexOf(nid(c.Id)) < 0) ids.push(nid(c.Id));
            return post('/Stingray/UserPrefs/hiddenChannels', ids);
          }).then(function () { toast('Hidden on every TV. Settings brings it back.'); return loadChannels(true); }).then(refresh, fail);
          closeDrawer();
        } }, 'Hide this channel') : null)
    ]);
  }

  // ---- Home ------------------------------------------------------------------------------------------------

  VIEWS.home = function (main) {
    return Promise.all([
      has('watching-now') ? get('/Stingray/WatchingNow').catch(function () { return []; }) : [],
      has('teams') ? get('/Stingray/Teams/Games?hours=24').catch(function () { return []; }) : [],
      get('/LiveTv/Timers').catch(function () { return { Items: [] }; }),
      has('reminders') ? get('/Stingray/Reminders').catch(function () { return []; }) : [],
      loadChannels()
    ]).then(function (r) {
      clear(main);
      var channelsById = {}; r[4].forEach(function (c) { channelsById[nid(c.Id)] = c; });
      main.appendChild(el('h2', { text: 'Hello, ' + state.user.Name }));
      // Access ending soon (the server's owner manages access with Wizarr)
      if (has('wizarr')) get('/Stingray/Wizarr/Me').then(function (w) {
        if (w && w.Text) main.insertBefore(el('div', { class: 'card notice', text: w.Text }), main.children[1] || null);
      }, function () {});

      var watching = r[0] || [];
      main.appendChild(el('section', null, el('h3', { text: 'Watching now' }),
        watching.length ? el('div', { class: 'grid-cards' }, watching.map(function (w) {
          var title = w.SeriesName ? w.SeriesName + (w.Season && w.Episode ? ' S' + w.Season + 'E' + w.Episode : '') + ' · ' + w.Name : w.Name;
          var pct = w.RunTimeTicks ? Math.min(100, 100 * w.PositionTicks / w.RunTimeTicks) : 0;
          return el('div', { class: 'item' },
            el('div', { class: 'title', text: title }),
            el('div', { class: 'meta', text: w.UserName + ' on ' + w.DeviceName + (w.Paused ? ' · paused' : '') + (w.Live ? ' · live' : '') }),
            pct ? el('div', { class: 'bar' }, el('i', { style: 'width:' + pct.toFixed(1) + '%' })) : null,
            el('div', { class: 'actions' },
              has('handoff') ? el('button', { class: 'primary', onclick: function () { playOnTv(w.ItemId, w.Live ? 0 : w.PositionTicks); } }, w.Live ? 'Watch on my TV' : 'Join on my TV') : null,
              w.CanTogether ? el('button', { onclick: function () { post('/Stingray/WatchingNow/Together' + qs({ sessionId: w.SessionId })).then(function () { toast('Asked. Their TV will offer Watch Together.'); }, fail); } }, 'Watch together') : null,
              el('button', { onclick: function () { openItem(w.ItemId); } }, 'Open')));
        })) : el('p', { class: 'empty', text: 'Nobody else is watching anything right now.' })));

      var games = r[1] || [];
      if (has('teams')) main.appendChild(el('section', null, el('h3', null, 'Your teams today ', el('a', { href: '#/gameday', text: 'Game Day \u203a' })),
        games.length ? el('div', { class: 'grid-cards' }, games.slice(0, 6).map(function (g) { return gameCard(g, channelsById[nid(g.ChannelId)]); }))
          : el('p', { class: 'empty' }, 'No games for your teams in the next 24 hours. ', el('a', { href: '#/teams', text: 'Choose your teams' }))));

      var timers = ((r[2] && r[2].Items) || []).filter(function (t) { return t.Status !== 'Cancelled'; }).slice(0, 6);
      main.appendChild(el('section', null, el('h3', null, 'Coming up to record ', el('a', { href: '#/recordings', text: 'Recordings \u203a' })),
        timers.length ? el('div', { class: 'grid-cards' }, timers.map(function (t) {
          return el('div', { class: 'item' }, el('div', { class: 'title', text: t.Name }),
            el('div', { class: 'meta', text: when(t.StartDate, t.EndDate) + ' · ' + (t.ChannelName || '') }));
        })) : el('p', { class: 'empty', text: 'Nothing is set to record.' })));

      var rem = r[3] || [];
      if (rem.length) main.appendChild(el('section', null, el('h3', { text: 'Your reminders' }),
        el('div', { class: 'grid-cards' }, rem.map(function (x) {
          return el('div', { class: 'item' }, el('div', { class: 'title', text: x.Name }), el('div', { class: 'meta', text: when(x.Start) + ' · ' + x.ChannelName }),
            el('div', { class: 'actions' }, el('button', { onclick: function () { del('/Stingray/Reminders' + qs({ programId: x.ProgramId })).then(route, fail); } }, 'Remove')));
        }))));
    });
  };

  function gameCard(g, channel) {
    var now = Date.now(), live_ = new Date(g.Start).getTime() <= now && new Date(g.End).getTime() > now;
    return el('div', { class: 'item' },
      el('div', { class: 'title' }, live_ ? el('span', { class: 'badge', text: 'LIVE' }) : null, live_ ? ' ' : null, g.Name),
      el('div', { class: 'meta', text: when(g.Start, g.End) + (channel ? ' · ' + (channel.ChannelNumber ? channel.ChannelNumber + ' ' : '') + channel.Name : '') + (g.Team ? ' · ' + g.Team : '') }),
      el('div', { class: 'actions' },
        live_ && has('handoff') ? el('button', { class: 'primary', onclick: function () { playOnTv(g.ChannelId, 0); } }, 'Watch on my TV') : null,
        live_ ? el('button', { onclick: function () { openItem(g.ChannelId); } }, 'Browser') : null,
        !live_ && has('reminders') ? el('button', { onclick: function () { post('/Stingray/Reminders' + qs({ programId: g.ProgramId })).then(function () { toast('Your TV will remind you.'); }, fail); } }, 'Remind me') : null,
        !live_ ? el('button', { onclick: function () {
          get('/LiveTv/Timers/Defaults' + qs({ programId: g.ProgramId })).then(function (d) { return post('/LiveTv/Timers', d); }).then(function () { toast('It will be recorded.'); }, fail);
        } }, 'Record') : null));
  }

  // ---- Guide -----------------------------------------------------------------------------------------------

  var FILTERS = [
    { name: 'Favorites', title: 'Favourites' }, { name: 'Local', title: 'Local' }, { name: 'Sports', title: 'Sports' },
    { name: 'MyTeams', title: 'My teams' }, { name: 'Movies', title: 'Films' }, { name: 'News', title: 'News' }, { name: 'Kids', title: 'Kids' }
  ];
  var guide = { offset: 0, search: '', adult: null };
  var isAdult = function (x) { return x === 'adult:only' || x === 'adult:none'; };

  // The ticked filters: remembered in this browser, except the adult ones, which last only while the page is open
  function guideToggles() {
    var t = [];
    try { t = JSON.parse(store.getItem('stingray.web.guide.' + state.userId) || '[]'); } catch (e) { t = []; }
    t = (Array.isArray(t) ? t : []).filter(function (x) { return !isAdult(x); });
    if (guide.adult && settingOn('stingray.showAdult', false)) t.push(guide.adult);
    return t;
  }
  function saveGuideToggles(t) {
    guide.adult = t.filter(isAdult)[0] || null;
    store.setItem('stingray.web.guide.' + state.userId, JSON.stringify(t.filter(function (x) { return !isAdult(x); })));
  }

  VIEWS.guide = function (main) {
    var toggles = guideToggles();
    var hours = window.innerWidth < 760 ? 2 : 3;
    var now = new Date();
    var start = new Date(now); start.setMinutes(now.getMinutes() < 30 ? 0 : 30, 0, 0);
    start = new Date(start.getTime() + guide.offset * 3600e3);
    var end = new Date(start.getTime() + hours * 3600e3);
    var extra = {};

    var jobs = [loadChannels(), loadTimers(), loadReminders(),
      toggles.indexOf('Local') >= 0 && has('locals') ? get('/Stingray/Locals/Channels').catch(function () { return []; }) : null,
      toggles.indexOf('MyTeams') >= 0 && has('teams') ? get('/Stingray/Teams/Games?hours=24').catch(function () { return []; }) : null];
    return Promise.all(jobs).then(function (r) {
      var channels = r[0];
      extra.local = {}; (r[3] || []).forEach(function (id) { extra.local[nid(id)] = true; });
      extra.teams = {}; (r[4] || []).forEach(function (g) { extra.teams[nid(g.ChannelId)] = true; });
      var catFrom = new Date(), catTo = new Date(Date.now() + 3 * 3600e3);
      var needCats = toggles.some(function (t) { return ['Sports', 'Movies', 'News', 'Kids'].indexOf(t) >= 0; });
      return Promise.all([loadPrograms(channels, start, end), needCats ? loadPrograms(channels, catFrom, catTo) : Promise.resolve([])]).then(function (pr) {
        drawGuide(main, channels, pr[0], pr[1], start, end, toggles, extra);
      });
    });
  };

  function drawGuide(main, channels, programs, soon, start, end, toggles, extra) {
    clear(main);
    var showAdult = settingOn('stingray.showAdult', false);
    var groups = {};
    channels.forEach(function (c) { (c.Tags || []).forEach(function (t) { var l = String(t).toLowerCase(); if (l !== 'adult' && l !== 'kids') groups[t] = true; }); });

    // Which channels each kind of toggle lets in
    var kinds = { Sports: 'IsSports', Movies: 'IsMovie', News: 'IsNews', Kids: 'IsKids' };
    var byKind = {}; Object.keys(kinds).forEach(function (k) { byKind[k] = {}; });
    soon.forEach(function (p) { Object.keys(kinds).forEach(function (k) { if (p[kinds[k]]) byKind[k][nid(p.ChannelId)] = true; }); });
    function matches(c) {
      var inc = toggles.filter(function (t) { return t !== 'adult:none'; });
      var tags = (c.Tags || []).map(function (t) { return String(t).toLowerCase(); });
      if (toggles.indexOf('adult:none') >= 0 && tags.indexOf('adult') >= 0) return false;
      if (!inc.length) return true;
      var id = nid(c.Id);
      return inc.some(function (t) {
        if (t === 'Favorites') return c.UserData && c.UserData.IsFavorite;
        if (t === 'Local') return extra.local[id];
        if (t === 'MyTeams') return extra.teams[id];
        if (kinds[t]) return byKind[t][id];
        if (t === 'adult:only') return tags.indexOf('adult') >= 0;
        if (t.slice(0, 4) === 'tag:') return tags.indexOf(t.slice(4).toLowerCase()) >= 0;
        return false;
      });
    }
    var q = guide.search.trim().toLowerCase();
    var shown = channels.filter(function (c) {
      if (!matches(c)) return false;
      return !q || (c.Name || '').toLowerCase().indexOf(q) >= 0 || String(c.ChannelNumber || '') === q;
    });

    // Toolbar
    var bar = el('div', { class: 'row' },
      el('h2', { text: 'Guide', style: 'margin:0' }), el('span', { class: 'spacer' }),
      el('input', { type: 'search', placeholder: 'Find a channel', value: guide.search, 'aria-label': 'Find a channel', oninput: function (ev) { guide.search = ev.target.value; drawGuide(main, channels, programs, soon, start, end, toggles, extra); var i = $('input[type=search]', main); i.focus(); i.setSelectionRange(i.value.length, i.value.length); } }),
      el('button', { onclick: function () { guide.offset -= 2; VIEWS.guide(main); } }, '\u2039 Earlier'),
      el('button', { onclick: function () { guide.offset = 0; VIEWS.guide(main); } }, 'Now'),
      el('button', { onclick: function () { guide.offset += 2; VIEWS.guide(main); } }, 'Later \u203a'));
    main.appendChild(bar);

    var tg = el('div', { class: 'toggles', role: 'group', 'aria-label': 'Show channels that match any of these' });
    var toggleBtn = function (name, title) {
      var on = name === 'All' ? toggles.length === 0 : toggles.indexOf(name) >= 0;
      return el('button', { class: on ? 'on' : '', 'aria-pressed': on ? 'true' : 'false', onclick: function () {
        var t = toggles.slice();
        if (name === 'All') t = [];
        else if (on) t = t.filter(function (x) { return x !== name; });
        else {
          if (name === 'adult:only' || name === 'adult:none') t = t.filter(function (x) { return x !== 'adult:only' && x !== 'adult:none'; });
          t.push(name);
        }
        saveGuideToggles(t);
        VIEWS.guide(main);
      } }, (on ? '\u2713 ' : '') + title);
    };
    tg.appendChild(toggleBtn('All', 'All channels'));
    FILTERS.forEach(function (f) {
      if (f.name === 'Local' && !has('locals')) return;
      if (f.name === 'MyTeams' && !has('teams')) return;
      tg.appendChild(toggleBtn(f.name, f.title));
    });
    var groupNames = Object.keys(groups).sort();
    if (groupNames.length) tg.appendChild(el('span', { class: 'lbl', text: 'Groups:' }));
    groupNames.forEach(function (g) { tg.appendChild(toggleBtn('tag:' + g, g)); });
    if (showAdult) { tg.appendChild(toggleBtn('adult:only', 'Adult channels')); tg.appendChild(toggleBtn('adult:none', 'No adult channels')); }
    main.appendChild(tg);
    main.appendChild(el('p', { class: 'muted', style: 'margin:-4px 0 10px;font-size:13px', text: shown.length + ' of ' + channels.length + ' channels' + (toggles.length ? ' · showing channels that match any ticked filter' : '') }));

    // Grid
    var span = end - start;
    var pos = function (d) { return Math.max(0, Math.min(100, 100 * (new Date(d) - start) / span)); };
    var head = el('div', { class: 'g-head' }, el('div', { style: 'padding:8px 10px;color:var(--sub);font-size:13px', text: day(start) }));
    var times = el('div', { class: 'g-times' });
    for (var t = start.getTime(); t < end.getTime(); t += 1800e3) times.appendChild(el('span', { style: 'left:' + pos(t) + '%', text: time(t) }));
    head.appendChild(times);
    var grid = el('div', { class: 'guide' }, head);
    var byChannel = {};
    programs.forEach(function (p) { (byChannel[nid(p.ChannelId)] = byChannel[nid(p.ChannelId)] || []).push(p); });
    var nowMs = Date.now();
    var refresh = function () { drawGuide(main, channels, programs, soon, start, end, toggles, extra); };
    var rows = 0;
    shown.forEach(function (c) {
      var progs = el('div', { class: 'g-progs' });
      var list = byChannel[nid(c.Id)] || [];
      if (!list.length) progs.appendChild(el('div', { class: 'g-empty', text: 'No guide information' }));
      list.forEach(function (p) {
        var l = pos(p.StartDate), w = pos(p.EndDate) - l;
        if (w <= 0) return;
        var s = new Date(p.StartDate).getTime(), e = new Date(p.EndDate).getTime();
        var cls = 'g-prog' + (s <= nowMs && e > nowMs ? ' now' : '') + (p.IsSports ? ' sport' : '') + (live.timers && live.timers[nid(p.Id)] ? ' rec' : '');
        progs.appendChild(el('button', { class: cls, style: 'left:' + l + '%;width:calc(' + w + '% - 2px)', title: p.Name + ' · ' + time(p.StartDate) + '–' + time(p.EndDate),
          onclick: function () { programDrawer(p, c, refresh); } },
          el('span', { class: 't', text: p.Name }), el('span', { class: 's', text: p.EpisodeTitle || time(p.StartDate) })));
      });
      if (nowMs > start.getTime() && nowMs < end.getTime()) progs.appendChild(el('div', { class: 'g-nowline', style: 'left:' + pos(nowMs) + '%' }));
      var fav = c.UserData && c.UserData.IsFavorite;
      grid.appendChild(el('div', { class: 'g-row' },
        el('button', { class: 'g-ch', title: c.Name, onclick: function () { channelDrawer(c, refresh); } },
          c.ImageTags && c.ImageTags.Primary ? el('img', { src: img(c.Id, 60), alt: '', loading: 'lazy' }) : null,
          el('span', { class: 'num', text: c.ChannelNumber || '' }),
          el('span', { class: 'nm', text: c.Name }), fav ? el('span', { class: 'fav', text: '\u2605', 'aria-label': 'favourite' }) : null),
        progs));
      rows++;
    });
    if (!rows) grid.appendChild(el('p', { class: 'empty', style: 'padding:16px', text: 'No channels match. Tick other filters, or All channels.' }));
    main.appendChild(grid);
    return Promise.resolve();
  }

  // ---- Game Day --------------------------------------------------------------------------------------------

  // ---- Networks: every show a channel airs in the coming days, and shows by genre or words across all ------------

  var NETWORK_ORDER = ['Locals', 'News', 'Entertainment', 'Reality & Lifestyle', 'Kids & Family', 'Movies & Premium', 'Sports', 'Regional Sports'];
  function hashParam(name) {
    var m = new RegExp('[?&]' + name + '=([^&]*)').exec(location.hash);
    return m ? decodeURIComponent(m[1]) : '';
  }

  VIEWS.networks = function (main) {
    if (!has('shows')) { clear(main); main.appendChild(el('p', { class: 'msg', text: 'Networks needs a newer Stingray Server.' })); return; }
    var channel = hashParam('channel'), genre = hashParam('genre'), words = hashParam('q');
    if (channel || genre || words) return showsView(main, channel, genre, words);
    return loadChannels().then(function (channels) {
      clear(main);
      var regular = channels.filter(function (c) { var n = parseFloat(c.ChannelNumber); return !(n >= 2000); });
      var search = el('input', { type: 'search', placeholder: 'Find a show on any channel (for example: Dragon Ball)', class: 'nw-search' });
      var form = el('form', { class: 'nw-find', onsubmit: function (e) { e.preventDefault(); if (search.value.trim()) location.hash = '#/networks?q=' + encodeURIComponent(search.value.trim()); } },
        search, el('button', { type: 'submit', class: 'primary' }, 'Find'));
      var quick = el('div', { class: 'chips' }, ['Anime', 'Comedy', 'Documentary', 'Reality', 'Cooking', 'Animated', 'Horror', 'Science fiction'].map(function (g) {
        return el('a', { class: 'chip', href: '#/networks?genre=' + encodeURIComponent(g) }, g);
      }));
      add(main, [el('h1', null, 'Networks'), el('p', { class: 'muted', text: 'Pick a network to see every show it airs in the next two weeks, or look across every channel.' }), form, quick]);
      var groups = {};
      regular.forEach(function (c) {
        var g = (c.Tags || []).filter(function (t) { return NETWORK_ORDER.indexOf(t) >= 0; })[0] || 'Other';
        (groups[g] = groups[g] || []).push(c);
      });
      NETWORK_ORDER.concat(['Other']).forEach(function (g) {
        if (!groups[g]) return;
        add(main, [el('h2', { class: 'nw-group', text: g }), el('div', { class: 'nw-grid' }, groups[g].map(function (c) {
          return el('a', { class: 'nw-tile', href: '#/networks?channel=' + nid(c.Id), title: c.Name },
            c.ImageTags && c.ImageTags.Primary ? el('img', { src: img(c.Id, 80), alt: '', loading: 'lazy' }) : el('span', { class: 'nw-noimg', text: c.Name }),
            el('span', { class: 'nw-name', text: c.Name }));
        }))]);
      });
    });
  };

  function showsView(main, channel, genre, words) {
    var kind = hashParam('kind') || 'all';
    var jobs = [get('/Stingray/Shows' + qs({ channel: channel, genre: genre, q: words, kind: kind === 'all' ? '' : kind, days: 14 })), loadChannels(), loadReminders()];
    return Promise.all(jobs).then(function (r) {
      var data = r[0], ch = channel ? r[1].filter(function (c) { return nid(c.Id) === channel; })[0] : null;
      clear(main);
      var title = ch ? ch.Name : genre ? genre + ' on every channel' : '\u201c' + words + '\u201d on every channel';
      var base = '#/networks?' + (channel ? 'channel=' + channel : genre ? 'genre=' + encodeURIComponent(genre) : 'q=' + encodeURIComponent(words));
      add(main, [
        el('p', null, el('a', { href: '#/networks' }, '\u2039 All networks')),
        el('h1', null, ch && ch.ImageTags && ch.ImageTags.Primary ? el('img', { src: img(ch.Id, 60), alt: '', class: 'nw-logo' }) : null, title),
        el('div', { class: 'chips' }, [['all', 'Everything'], ['series', 'Shows'], ['movies', 'Films']].map(function (k) {
          return el('a', { class: 'chip' + (kind === k[0] ? ' on' : ''), href: base + (k[0] === 'all' ? '' : '&kind=' + k[0]) }, k[1]);
        }))
      ]);
      if (channel && data.Genres.length) {
        var chosen = hashParam('g');
        add(main, el('div', { class: 'chips' }, [el('a', { class: 'chip' + (chosen ? '' : ' on'), href: base + (kind !== 'all' ? '&kind=' + kind : '') }, 'All genres')]
          .concat(data.Genres.slice(0, 14).map(function (g) {
            return el('a', { class: 'chip' + (chosen === g.Name ? ' on' : ''), href: base + (kind !== 'all' ? '&kind=' + kind : '') + '&g=' + encodeURIComponent(g.Name) }, g.Name + ' (' + g.Count + ')');
          }))));
        if (chosen) data.Shows = data.Shows.filter(function (s) { return s.Genres.indexOf(chosen) >= 0; });
      }
      var ruleGenre = channel ? hashParam('g') : genre;
      if (has('record-wishlists') && (ruleGenre || words)) {
        add(main, el('p', null, el('button', { onclick: function () { wishlistDrawer({ Genre: ruleGenre || '', Words: words || '', ChannelId: channel || '', ChannelName: ch ? ch.Name : '' }); } },
          'Record these automatically…')));
      }
      if (!data.Shows.length) { add(main, el('p', { class: 'muted', text: 'Nothing in the guide for the next two weeks.' })); return; }
      add(main, el('p', { class: 'muted', text: data.Shows.length + (data.Shows.length === 1 ? ' show' : ' shows') + ', soonest first.' }));
      var refresh = function () { route(); };
      add(main, el('div', { class: 'nw-shows' }, data.Shows.map(function (s) {
        var rec = s.SeriesTimerId || s.Next.TimerId;
        return el('button', { class: 'nw-show', type: 'button', onclick: function () { showDrawer(s, channel, refresh); } },
          s.ImageProgramId ? el('img', { src: img(s.ImageProgramId, 240), alt: '', loading: 'lazy' }) : el('img', { src: img(s.Next.ChannelId, 120), alt: '', loading: 'lazy', class: 'nw-fallback' }),
          el('span', { class: 'nw-show-body' },
            el('strong', null, s.Name),
            el('span', { class: 'nw-tags' }, s.Next.OnNow ? el('span', { class: 'badge live', text: 'ON NOW' }) : null,
              s.NewAirings ? el('span', { class: 'badge new', text: 'NEW' }) : null, rec ? el('span', { class: 'badge', text: 'REC' }) : null),
            el('span', { class: 'sub', text: (s.Next.OnNow ? 'On now' : when(s.Next.Start)) + (channel ? '' : ' · ' + s.Next.ChannelName) }),
            el('span', { class: 'sub', text: s.Genres.slice(0, 3).join(', ') + (s.Airings > 1 ? (s.Genres.length ? ' · ' : '') + s.Airings + ' airings' : '') })));
      })));
    });
  }


  // ---- Wishlists: "record anything like this" -------------------------------------------------------------

  function wishlistDrawer(rule) {
    var newOnly = el('input', { type: 'checkbox', id: 'wl-new', checked: true });
    var what = [rule.Genre, rule.Words ? '\u201c' + rule.Words + '\u201d' : ''].filter(Boolean).join(' with ');
    openDrawer([
      el('h2', { id: 'drawer-title', text: 'Record ' + what + ' automatically' }),
      el('p', { class: 'sub', text: 'Stingray checks the guide every half hour and records each match once, ' + (rule.ChannelName ? 'on ' + rule.ChannelName + '.' : 'on any of your channels (adult channels left out).') }),
      el('p', null, el('label', null, newOnly, ' Only new episodes and premieres')),
      el('div', { class: 'actions' }, el('button', { class: 'primary', onclick: function () {
        post('/Stingray/Wishlists', { Genre: rule.Genre, Words: rule.Words, ChannelId: rule.ChannelId, NewOnly: newOnly.checked })
          .then(function () { toast('Added to your Wishlists. Matches will appear in Recordings shortly.'); closeDrawer(); }, fail);
      } }, 'Add to my Wishlists'))
    ]);
  }

  function wishlistSection(w) {
    var rules = w.Rules || [];
    return el('section', null, el('h3', { text: 'Wishlists' }),
      el('p', { class: 'sub', text: 'Shows matching these are recorded automatically. Add one from Networks: pick a genre or search, then \u201cRecord these automatically\u201d.' }),
      rules.length ? el('table', { class: 'list' }, rules.map(function (x) {
        var coming = (x.Coming || []).slice(0, 3).map(function (c) { return c.Name + (c.Episode ? ' \u00b7 ' + c.Episode : '') + ' (' + when(c.Start) + ')'; });
        return el('tr', null, el('td', { text: x.Text }),
          el('td', { class: 'muted', text: coming.length ? coming.join('; ') + ((x.Coming || []).length > 3 ? '; and more' : '') : 'nothing set to record yet' }),
          el('td', null, el('button', { onclick: function () {
            if (confirm('Remove \u201c' + x.Text + '\u201d? Its coming recordings are cancelled too.')) del('/Stingray/Wishlists/' + encodeURIComponent(x.Id)).then(function (r) { toast('Removed' + (r && r.Cancelled ? '; ' + r.Cancelled + ' recordings cancelled.' : '.')); route(); }, fail);
          } }, 'Remove')));
      })) : el('p', { class: 'empty', text: 'No Wishlists yet.' }));
  }

  function seriesTimer(programId, mode) {
    return get('/LiveTv/Timers/Defaults' + qs({ programId: programId })).then(function (d) {
      d.RecordAnyTime = true; d.SkipEpisodesInLibrary = true;
      d.RecordNewOnly = mode === 'new'; d.RecordAnyChannel = mode === 'missing';
      return post('/LiveTv/SeriesTimers', d);
    });
  }

  function showDrawer(s, channel, refresh) {
    var actions = el('div', { class: 'actions' });
    if (s.Next.OnNow) add(actions, watchButtons(s.Next.ChannelId, 0));
    if (!s.IsMovie) {
      if (s.SeriesTimerId) {
        add(actions, el('button', { onclick: function () {
          del('/LiveTv/SeriesTimers/' + encodeURIComponent(s.SeriesTimerId)).then(function () { toast('Series recording stopped.'); refresh(); }, fail); closeDrawer();
        } }, 'Stop recording this series'));
      } else {
        add(actions, el('button', { class: 'primary', onclick: function () {
          seriesTimer(s.Next.ProgramId, 'new').then(function () { toast('New episodes of ' + s.Name + ' will be recorded.'); refresh(); }, fail); closeDrawer();
        } }, 'Record new episodes'));
        add(actions, el('button', { onclick: function () {
          seriesTimer(s.Next.ProgramId, 'missing').then(function () { toast('Episodes you don\u2019t have will be recorded, on any channel.'); refresh(); }, fail); closeDrawer();
        } }, 'Record episodes I don\u2019t have'));
      }
    }
    if (s.Next.TimerId) {
      add(actions, el('button', { onclick: function () {
        del('/LiveTv/Timers/' + encodeURIComponent(s.Next.TimerId)).then(function () { toast('Recording cancelled.'); refresh(); }, fail); closeDrawer();
      } }, 'Cancel the next recording'));
    } else if (!s.SeriesTimerId) {
      add(actions, el('button', { onclick: function () {
        get('/LiveTv/Timers/Defaults' + qs({ programId: s.Next.ProgramId })).then(function (d) { return post('/LiveTv/Timers', d); })
          .then(function () { toast('The next airing will be recorded.'); refresh(); }, fail); closeDrawer();
      } }, s.IsMovie ? 'Record' : 'Record the next one'));
    }
    var reminder = live.reminders && live.reminders[nid(s.Next.ProgramId)];
    if (has('reminders') && !s.Next.OnNow) {
      add(actions, reminder
        ? el('button', { onclick: function () { del('/Stingray/Reminders' + qs({ programId: nid(s.Next.ProgramId) })).then(function () { toast('Reminder removed.'); return loadReminders(); }).then(refresh, fail); closeDrawer(); } }, 'Remove reminder')
        : el('button', { onclick: function () { post('/Stingray/Reminders' + qs({ programId: nid(s.Next.ProgramId) })).then(function () { toast('Your TV will remind you when it starts.'); return loadReminders(); }).then(refresh, fail); closeDrawer(); } }, 'Remind me'));
    }
    var list = el('ul', { class: 'nw-airings' }, el('li', { class: 'muted', text: 'Loading airings\u2026' }));
    openDrawer([
      el('h2', { id: 'drawer-title', text: s.Name }),
      el('p', { class: 'sub', text: [s.IsMovie ? 'Film' : null, s.Genres.join(', '), s.Channels.join(', ')].filter(Boolean).join(' · ') }),
      s.SeriesTimerId ? el('p', null, el('span', { class: 'badge', text: 'REC' }), ' This series is being recorded') : null,
      actions,
      s.Overview ? el('p', { class: 'overview', text: s.Overview }) : null,
      el('h3', null, 'Coming up'), list
    ]);
    get('/Stingray/Shows/Airings' + qs({ key: s.Key, channel: channel, days: 14 })).then(function (r) {
      clear(list);
      add(list, (r.Airings || []).slice(0, 40).map(function (a) {
        return el('li', null, el('span', null, when(a.Start, a.End)), ' ', a.IsNew ? el('span', { class: 'badge new', text: 'NEW' }) : null,
          el('span', { class: 'sub', text: [a.Episode, channel ? null : (a.ChannelNumber ? a.ChannelNumber + ' ' : '') + (a.ChannelName || '')].filter(Boolean).join(' · ') }));
      }));
    }, function () { clear(list); });
  }

  VIEWS.gameday = function (main) {
    if (!has('teams')) { clear(main); main.appendChild(el('p', { class: 'empty', text: 'Game Day needs a newer Stingray Server.' })); return; }
    return Promise.all([get('/Stingray/Teams/Games?hours=72'), loadChannels(), get('/Stingray/Teams')]).then(function (r) {
      clear(main);
      main.appendChild(el('h2', { text: 'Game Day' }));
      var mine = (r[2] && r[2].Mine) || [];
      main.appendChild(el('p', { class: 'sub' }, mine.length ? 'Games for ' + mine.join(', ') + ' in the next 3 days. ' : 'You haven\u2019t chosen any teams yet. ', el('a', { href: '#/teams', text: mine.length ? 'Change teams' : 'Choose your teams' })));
      var byId = {}; r[1].forEach(function (c) { byId[nid(c.Id)] = c; });
      var games = r[0] || [];
      if (!games.length) { main.appendChild(el('p', { class: 'empty', text: 'No games found in the guide for your teams yet.' })); return; }
      var lastDay = '', wrap = null;
      games.forEach(function (g) {
        var d = day(g.Start);
        if (d !== lastDay) { lastDay = d; main.appendChild(el('h3', { text: d })); wrap = el('div', { class: 'grid-cards' }); main.appendChild(wrap); }
        wrap.appendChild(gameCard(g, byId[nid(g.ChannelId)]));
      });
    });
  };

  // ---- Teams and local channels ----------------------------------------------------------------------------

  VIEWS.teams = function (main) {
    return Promise.all([has('teams') ? get('/Stingray/Teams') : null, has('locals') ? get('/Stingray/Locals') : null]).then(function (r) {
      clear(main);
      var t = r[0], loc = r[1];
      if (t) {
        var chosen = {}; (t.Mine || []).forEach(function (n) { chosen[n] = true; });
        var leagues = {};
        (t.Known || []).forEach(function (k) { (leagues[k.League] = leagues[k.League] || []).push(k.Name); });
        var rec = el('input', { type: 'checkbox', checked: t.Record ? true : null });
        var sta = t.CanAddStations ? el('input', { type: 'checkbox', checked: t.Stations ? true : null }) : null;
        var box = el('div', { class: 'leagues' }, Object.keys(leagues).sort().map(function (lg) {
          return el('div', { class: 'league card' }, el('h4', { text: lg }), leagues[lg].sort().map(function (n) {
            return el('label', null, el('input', { type: 'checkbox', value: n, checked: chosen[n] ? true : null }), n);
          }));
        }));
        main.appendChild(el('section', null, el('h2', { text: 'My teams' }),
          el('p', { class: 'sub', text: 'Your teams come first in Game Day and the My teams filter, on every TV.' }),
          el('label', { class: 'check' }, rec, el('span', null, 'Record my teams\u2019 games', el('small', { text: 'Every game found in the guide is set to record.' }))),
          sta ? el('label', { class: 'check' }, sta, el('span', null, 'Add my teams\u2019 home stations', el('small', { text: 'Adds the local stations from each team\u2019s home area to your channels.' }))) : null,
          box,
          el('p', null, el('button', { class: 'primary', onclick: function () {
            var teams = Array.prototype.map.call(box.querySelectorAll('input:checked'), function (i) { return i.value; });
            var body = { Teams: teams, Record: rec.checked }; if (sta) body.Stations = sta.checked;
            post('/Stingray/Teams', body).then(function () { toast('Saved.'); }, fail);
          } }, 'Save my teams'))));
      }
      if (loc) {
        var zip = el('input', { inputmode: 'numeric', maxlength: '5', value: loc.Zip || '', placeholder: 'ZIP code', style: 'width:120px', 'aria-label': 'ZIP code' });
        var list = el('div');
        var draw = function (data) {
          clear(list);
          var st = (data && data.Stations) || [];
          if (!st.length) { list.appendChild(el('p', { class: 'empty', text: data && data.Zip ? 'No stations found near that ZIP code.' : 'Enter your ZIP code to see the stations near you.' })); return; }
          list.appendChild(el('table', { class: 'list' }, el('tr', null, ['', 'Station', 'Network', 'Where', 'Channel'].map(function (h) { return el('th', { text: h }); })),
            st.map(function (s) {
              return el('tr', null, el('td', { text: s.InLineup ? '\u2713' : '\u2717' }), el('td', { text: s.Call + (s.Favorite ? ' \u2605' : '') }), el('td', { text: s.Network || '' }),
                el('td', { text: (s.City || '') + (s.State ? ', ' + s.State : '') + (s.Miles !== undefined ? ' · ' + Math.round(s.Miles) + ' mi' : '') }),
                el('td', { text: s.InLineup ? (s.ChannelNumber || '') + ' ' + (s.ChannelName || '') : 'not in your channels' }));
            })));
          list.appendChild(el('p', null, el('button', { onclick: function () { post('/Stingray/Locals/Favorites').then(function () { toast('Your local stations are in your favourites.'); return get('/Stingray/Locals'); }).then(draw, fail); } }, 'Add them to my favourites')));
        };
        main.appendChild(el('section', null, el('h2', { text: 'My local channels' }),
          el('p', { class: 'sub', text: 'Your ZIP code finds your area\u2019s local stations.' + (loc.CanAdd ? ' Your server adds any it has that aren\u2019t in your channels yet (they can take a few minutes to appear).' : '') }),
          el('div', { class: 'row' }, zip, el('button', { class: 'primary', onclick: function () {
            post('/Stingray/Locals', { Zip: zip.value.trim() }).then(function (d) { toast('Saved.'); draw(d && d.Stations ? d : null); return get('/Stingray/Locals'); }).then(draw, fail);
          } }, 'Save')),
          list));
        draw(loc);
      }
      if (!t && !loc) main.appendChild(el('p', { class: 'empty', text: 'Teams and local channels need a newer Stingray Server.' }));
    });
  };

  // ---- Recordings ------------------------------------------------------------------------------------------

  VIEWS.recordings = function (main) {
    return Promise.all([
      get('/LiveTv/Timers'), get('/LiveTv/SeriesTimers').catch(function () { return { Items: [] }; }),
      get('/LiveTv/Recordings' + qs({ userId: state.userId, limit: 40, enableImages: false, fields: 'Overview' })).catch(function () { return { Items: [] }; }),
      has('dvr-status') ? get('/Stingray/Recordings/Status').catch(function () { return null; }) : null,
      has('record-wishlists') ? get('/Stingray/Wishlists').catch(function () { return null; }) : null
    ]).then(function (r) {
      clear(main);
      main.appendChild(el('h2', { text: 'Recordings' }));
      var st = r[3];
      if (st && st.TotalBytes) {
        var tb = function (b) { return (b / 1e12).toFixed(1) + ' TB'; };
        main.appendChild(el('p', { class: st.LowSpace ? 'msg' : 'sub', text: tb(st.FreeBytes) + ' free of ' + tb(st.TotalBytes) + (st.StreamLimit ? ' · your TV service allows ' + st.StreamLimit + ' at once' : '') }));
      }
      var timers = ((r[0] && r[0].Items) || []).filter(function (x) { return x.Status !== 'Cancelled'; });
      main.appendChild(el('section', null, el('h3', { text: 'Scheduled' }),
        timers.length ? el('table', { class: 'list' }, timers.map(function (x) {
          return el('tr', null, el('td', { text: x.Name + (x.EpisodeTitle ? ' · ' + x.EpisodeTitle : '') }), el('td', { class: 'muted', text: when(x.StartDate, x.EndDate) }),
            el('td', { class: 'muted', text: x.ChannelName || '' }),
            el('td', null, el('button', { onclick: function () { if (confirm('Cancel recording ' + x.Name + '?')) del('/LiveTv/Timers/' + encodeURIComponent(x.Id)).then(function () { toast('Cancelled.'); route(); }, fail); } }, 'Cancel')));
        })) : el('p', { class: 'empty', text: 'Nothing scheduled.' })));
      var series = (r[1] && r[1].Items) || [];
      main.appendChild(el('section', null, el('h3', { text: 'Series' }),
        series.length ? el('table', { class: 'list' }, series.map(function (x) {
          return el('tr', null, el('td', { text: x.Name }), el('td', { class: 'muted', text: x.RecordAnyChannel ? 'any channel' : (x.ChannelName || '') }),
            el('td', null, el('button', { onclick: function () { if (confirm('Stop recording every episode of ' + x.Name + '?')) del('/LiveTv/SeriesTimers/' + encodeURIComponent(x.Id)).then(function () { toast('Series recording stopped.'); route(); }, fail); } }, 'Stop')));
        })) : el('p', { class: 'empty', text: 'No series set to record.' })));
      if (r[4]) main.appendChild(wishlistSection(r[4]));
      var recs = (r[2] && r[2].Items) || [];
      main.appendChild(el('section', null, el('h3', { text: 'Recorded' }),
        recs.length ? el('div', { class: 'grid-cards' }, recs.map(function (x) {
          return el('div', { class: 'item' }, el('div', { class: 'title', text: (x.SeriesName ? x.SeriesName + ' · ' : '') + x.Name }),
            el('div', { class: 'meta', text: x.StartDate ? when(x.StartDate) : '' }), el('div', { class: 'actions' }, watchButtons(x.Id, 0)));
        })) : el('p', { class: 'empty', text: 'No recordings yet.' })));
    });
  };

  // ---- Requests (Seerr) ------------------------------------------------------------------------------------

  VIEWS.requests = function (main) {
    if (!has('seerr')) { clear(main); main.appendChild(el('p', { class: 'empty', text: 'Requests aren\u2019t set up on this server.' })); return; }
    return Promise.all([get('/Stingray/Seerr/Me'), get('/Stingray/Seerr/Discover/trending').catch(function () { return []; }), get('/Stingray/Seerr/Requests').catch(function () { return []; })]).then(function (r) {
      clear(main);
      var me = r[0] || {};
      main.appendChild(el('h2', { text: 'Requests' }));
      if (!me.Linked) { main.appendChild(el('p', { class: 'msg', text: me.Message || 'Your account isn\u2019t linked to the request service yet. Ask your server\u2019s owner.' })); return; }
      var results = el('div');
      var search = el('input', { type: 'search', placeholder: 'Search films and shows', style: 'min-width:260px', 'aria-label': 'Search films and shows' });
      var showTitles = function (list, heading) {
        clear(results);
        results.appendChild(el('h3', { text: heading }));
        if (!list || !list.length) { results.appendChild(el('p', { class: 'empty', text: 'Nothing found.' })); return; }
        results.appendChild(el('div', { class: 'posters' }, list.map(function (x) {
          var can = x.Type === 'movie' ? me.CanRequestMovies : me.CanRequestShows;
          var status = x.Status || x.Availability || '';
          return el('div', { class: 'poster' }, x.Poster ? el('img', { src: x.Poster, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : el('img', { alt: '' }),
            el('div', { class: 'p-body' }, el('div', { class: 'title', text: x.Title }), el('div', { class: 'muted', style: 'font-size:12px', text: [x.Year, x.Type === 'tv' ? 'Show' : 'Film', status].filter(Boolean).join(' · ') }),
              can && !status ? el('button', { onclick: function (ev) {
                ev.target.disabled = true;
                post('/Stingray/Seerr/Request' + qs({ type: x.Type, tmdbId: x.TmdbId })).then(function () { ev.target.textContent = 'Requested'; toast('Requested ' + x.Title + '.'); }, function (e) { ev.target.disabled = false; fail(e); });
              } }, 'Request') : null));
        })));
      };
      main.appendChild(el('form', { class: 'row', onsubmit: function (ev) {
        ev.preventDefault();
        if (!search.value.trim()) { showTitles(r[1], 'Trending'); return; }
        get('/Stingray/Seerr/Search' + qs({ query: search.value.trim() })).then(function (list) { showTitles(list, 'Results for \u201c' + search.value.trim() + '\u201d'); }, fail);
      } }, search, el('button', { type: 'submit', class: 'primary' }, 'Search')));
      main.appendChild(results);
      showTitles(r[1], 'Trending');
      var reqs = r[2] || [];
      main.appendChild(el('section', null, el('h3', { text: 'Your requests' }),
        reqs.length ? el('table', { class: 'list' }, reqs.map(function (x) {
          return el('tr', null, el('td', { text: x.Title + (x.Year ? ' (' + x.Year + ')' : '') }), el('td', { class: 'muted', text: x.Status + (x.Progress ? ' · ' + x.Progress : '') }), el('td', { class: 'muted', text: x.Added ? day(x.Added) : '' }));
        })) : el('p', { class: 'empty', text: 'You haven\u2019t asked for anything yet.' })));
    });
  };

  // ---- Settings --------------------------------------------------------------------------------------------

  VIEWS.settings = function (main) {
    return Promise.all([loadSettings(), has('userprefs') ? get('/Stingray/UserPrefs/hiddenChannels').catch(function () { return []; }) : [],
      get('/LiveTv/Channels' + qs({ userId: state.userId, fields: 'Tags', limit: 5000, enableImages: false }))]).then(function (r) {
      clear(main);
      main.appendChild(el('h2', { text: 'Settings' }));
      if (!has('userprefs')) { main.appendChild(el('p', { class: 'empty', text: 'Settings that follow you need a newer Stingray Server.' })); return; }
      main.appendChild(el('p', { class: 'sub', text: 'These follow you to every TV running Stingray.' }));
      var check = function (key, def, title, help) {
        var box = el('input', { type: 'checkbox', checked: settingOn(key, def) ? true : null, onchange: function () {
          var c = {}; c[key] = box.checked ? 'true' : 'false';
          saveSettings(c).then(function () { live.channels = null; toast('Saved.'); }, fail);
        } });
        return el('label', { class: 'check' }, box, el('span', null, title, el('small', { text: help })));
      };
      main.appendChild(el('section', null,
        has('watching-now') ? check('stingray.shareWatching', true, 'Let others see what I\u2019m watching', 'Shows what you\u2019re watching in Watching now for others on this server, so they can join.') : null,
        has('locals-hidden') ? check('stingray.showAllLocals', false, 'Show other areas\u2019 local channels', 'Your server may carry stations for several areas; normally you see only yours.') : null,
        el('p', { class: 'muted', text: 'Adult channels: ' + (settingOn('stingray.showAdult', false) ? 'shown' : 'hidden') + '. Change this on your TV (Settings > Live TV > Channels), where it asks for your profile\u2019s PIN.' })));

      var tags = {}; ((r[2] && r[2].Items) || []).forEach(function (c) { (c.Tags || []).forEach(function (t) { var l = String(t).toLowerCase(); if (l !== 'adult' && l !== 'kids') tags[t] = true; }); });
      var hiddenTags = []; try { hiddenTags = JSON.parse(setting('stingray.hiddenTags', '[]')) || []; } catch (e) { hiddenTags = []; }
      var names = Object.keys(tags).sort();
      if (names.length) main.appendChild(el('section', null, el('h3', { text: 'Channel groups' }), el('p', { class: 'sub', text: 'Untick a group to hide its channels from your guide, channel surfing and rows.' }),
        el('div', { class: 'leagues' }, names.map(function (n) {
          var box = el('input', { type: 'checkbox', checked: hiddenTags.indexOf(n) < 0 ? true : null, onchange: function () {
            var h = hiddenTags.filter(function (x) { return x !== n; }); if (!box.checked) h.push(n); hiddenTags = h;
            saveSettings({ 'stingray.hiddenTags': JSON.stringify(h) }).then(function () { live.channels = null; toast('Saved.'); }, fail);
          } });
          return el('label', { class: 'check', style: 'margin:4px 0' }, box, n);
        }))));

      var hidden = r[1] || [];
      var byId = {}; ((r[2] && r[2].Items) || []).forEach(function (c) { byId[nid(c.Id)] = c; });
      main.appendChild(el('section', null, el('h3', { text: 'Hidden channels' }),
        hidden.length ? el('table', { class: 'list' }, hidden.map(function (id) {
          var c = byId[nid(id)];
          return el('tr', null, el('td', { text: c ? (c.ChannelNumber ? c.ChannelNumber + ' ' : '') + c.Name : 'A channel no longer on the server' }),
            el('td', null, el('button', { onclick: function () {
              post('/Stingray/UserPrefs/hiddenChannels', hidden.filter(function (x) { return nid(x) !== nid(id); })).then(function () { live.channels = null; toast('It\u2019s back.'); route(); }, fail);
            } }, 'Show it again')));
        })) : el('p', { class: 'empty', text: 'You haven\u2019t hidden any channels.' })));

      if (state.user.Policy && state.user.Policy.IsAdministrator && has('wizarr')) main.appendChild(inviteSection());

      if (state.user.Policy && state.user.Policy.IsAdministrator) {
        main.appendChild(el('section', null, el('h3', { text: 'For the server\u2019s owner' }),
          el('p', null, el('a', { href: BASE + '/web/#/configurationpage?name=' + encodeURIComponent('Stingray Server'), target: '_blank', rel: 'noopener', text: 'Stingray Server settings' }), ' · ',
            el('a', { href: BASE + '/web/#/configurationpage?name=StingrayDashboard', target: '_blank', rel: 'noopener', text: 'Stingray dashboard' }), ' · ',
            el('a', { href: BASE + '/Stingray/Get', target: '_blank', rel: 'noopener', text: 'Get Stingray page (for your users\u2019 Rokus)' }))));
      }
      main.appendChild(el('p', { class: 'muted', style: 'margin-top:30px;font-size:13px', text: 'Stingray Server ' + (state.info.Version || '') }));
    });
  };

  // ---- Invite someone (administrators, with Wizarr) -------------------------------------------------------

  function inviteSection() {
    var linkDays = el('select', { 'aria-label': 'The link works for' },
      [['7', 'a week'], ['1', 'a day'], ['30', 'a month'], ['0', 'until used']].map(function (o) { return el('option', { value: o[0], text: o[1] }); }));
    var access = el('select', { 'aria-label': 'Their account lasts' },
      [['0', 'for good'], ['7', 'a week'], ['30', 'a month'], ['90', '3 months'], ['365', 'a year']].map(function (o) { return el('option', { value: o[0], text: o[1] }); }));
    var people = el('input', { type: 'number', min: '0', max: '50', value: '1', style: 'width:80px', 'aria-label': 'How many people' });
    var label = el('input', { placeholder: 'Who it\u2019s for (only you see this)', style: 'min-width:240px', 'aria-label': 'Who it is for' });
    var liveTv = el('input', { type: 'checkbox', checked: true });
    var out = el('div');
    var button = el('button', { class: 'primary', onclick: function () {
      button.disabled = true; clear(out).appendChild(el('p', { class: 'sub', text: 'Asking Wizarr\u2026' }));
      post('/Stingray/Wizarr/Invite', { LinkDays: parseInt(linkDays.value, 10), AccessDays: parseInt(access.value, 10), People: parseInt(people.value, 10) || 0, Label: label.value, LiveTv: liveTv.checked })
        .then(function (r) {
          clear(out);
          out.appendChild(el('div', { class: 'cmd' }, el('pre', { text: r.Link }), el('button', { onclick: function () {
            (navigator.clipboard ? navigator.clipboard.writeText(r.Link) : Promise.reject()).then(function () { toast('Copied.'); }, function () { toast('Select the link and copy it.'); });
          } }, 'Copy')));
          out.appendChild(el('p', { class: 'sub', text: 'Send this link. Wizarr makes their account and then shows them how to get Stingray (if you added the Get Stingray step to its wizard).' }));
        }, function (e) { clear(out).appendChild(el('p', { class: 'msg', text: e.message })); })
        .then(function () { button.disabled = false; });
    } }, 'Make the invitation');
    return el('section', null, el('h3', { text: 'Invite someone' }),
      el('p', { class: 'sub', text: 'Makes an invitation in Wizarr for this server: one link that creates their account.' }),
      el('div', { class: 'row' }, el('span', { text: 'The link works for' }), linkDays, el('span', { text: 'their account lasts' }), access, el('span', { text: 'people' }), people),
      el('div', { class: 'row', style: 'margin-top:8px' }, label, el('label', { class: 'check', style: 'margin:0' }, liveTv, el('span', { text: 'Live TV' }))),
      el('p', null, button), out);
  }

  // ---- Get the TV app (how to put Stingray on a Roku) -------------------------------------------------------

  // ---- Guide check (administrators): reported channels, a still from the stream, and each candidate guide's "on now"


  // ---- Control room: every part of the TV system at a glance (administrators) --------------------------------

  var CONTROL_ACTIONS = {
    'refresh-guide': 'Refresh guide now', 'sort-copies': 'Sort copies', 'lineup-preview': 'Preview Line-up',
    'streamguard-check': 'Check now', 'watchdog-check': 'Check now', 'iptv-results': 'Last results', 'underfed-status': 'Status'
  };
  var CONTROL_GROUPS = ['Home server', 'Stingray', 'TV service', 'Guide sources', 'Dispatcharr plugins', 'Linked services'];
  var LEVEL_WORDS = { ok: 'All good', warn: 'Worth a look', problem: 'Needs attention', off: 'Off' };
  var controlTimer = null;

  VIEWS.control = function (main) {
    if (!(state.user.Policy && state.user.Policy.IsAdministrator)) { clear(main); main.appendChild(el('p', { class: 'msg', text: 'Only the server\u2019s administrators can open the control room.' })); return; }
    document.title = 'Control room \u00b7 Stingray';
    clearInterval(controlTimer);
    // Refresh every minute while the page is open
    controlTimer = setInterval(function () {
      if (location.hash.indexOf('#/control') !== 0) { clearInterval(controlTimer); return; }
      get('/Stingray/ControlRoom').then(function (d) { drawControl(main, d); }, function () {});
    }, 60000);
    return get('/Stingray/ControlRoom').then(function (d) { drawControl(main, d); });
  };

  function drawControl(main, d) {
    clear(main);
    var overall = d.Overall || 'ok';
    add(main, [
      el('h1', null, el('span', { class: 'cr-dot cr-' + overall, title: LEVEL_WORDS[overall] }), ' Control room'),
      el('p', { class: 'sub' }, 'Every part of the TV system at a glance. Updated ' + time(d.Time) + '; refreshes every minute. ',
        el('a', { href: 'https://github.com/sudoicezen/stingray/blob/stingray/docs/stingray/HOW-IT-FITS.md', target: '_blank', rel: 'noopener' }, 'How it all fits \u203a'))
    ]);
    var attention = d.Attention || [];
    var box = el('div', { class: 'card cr-attention' }, el('h2', { text: attention.length ? 'Needs you' : 'Nothing needs you' }));
    if (!attention.length) box.appendChild(el('p', { class: 'muted', text: 'Everything is working.' }));
    attention.forEach(function (a) {
      box.appendChild(el('a', { class: 'cr-att', href: '#/control', onclick: function (e) { e.preventDefault(); var t = document.getElementById('cr-' + a.Key); if (t) { t.scrollIntoView({ behavior: 'smooth', block: 'center' }); t.classList.add('cr-flash'); setTimeout(function () { t.classList.remove('cr-flash'); }, 1600); } } },
        el('span', { class: 'cr-dot cr-' + a.Level }), el('strong', { text: a.Name }), el('span', { class: 'sub', text: ' \u2014 ' + a.Summary })));
    });
    main.appendChild(box);
    var tiles = d.Tiles || [];
    CONTROL_GROUPS.forEach(function (g) {
      var inGroup = tiles.filter(function (t) { return t.Group === g; });
      if (!inGroup.length) return;
      add(main, [el('h2', { class: 'cr-group', text: g }), el('div', { class: 'cr-grid' }, inGroup.map(controlTile))]);
    });
  }

  function controlTile(t) {
    var actions = (t.Actions || []).map(function (id) {
      return el('button', { onclick: function (e) {
        var b = e.currentTarget; b.disabled = true; var was = b.textContent; b.textContent = 'Working\u2026';
        post('/Stingray/ControlRoom/Action' + qs({ id: id })).then(function (r) {
          b.disabled = false; b.textContent = was;
          var text = (r && r.Message) || 'Done.';
          openDrawer([el('h2', { id: 'drawer-title', text: t.Name + ': ' + (CONTROL_ACTIONS[id] || id) }), el('pre', { class: 'cr-pre', text: text })]);
        }, function (err) { b.disabled = false; b.textContent = was; fail(err); });
      } }, CONTROL_ACTIONS[id] || id);
    });
    return el('div', { class: 'cr-tile cr-tile-' + t.Level, id: 'cr-' + t.Key },
      el('div', { class: 'cr-head' }, el('span', { class: 'cr-dot cr-' + t.Level, title: LEVEL_WORDS[t.Level] }), el('strong', { text: t.Name })),
      el('div', { class: 'cr-summary', text: t.Summary }),
      (t.Details || []).length ? el('ul', { class: 'cr-details' }, t.Details.map(function (x) { return el('li', { text: x }); })) : null,
      actions.length ? el('div', { class: 'actions' }, actions) : null);
  }

  VIEWS.guidecheck = function (main) {
    if (!(state.user.Policy && state.user.Policy.IsAdministrator)) { clear(main); main.appendChild(el('p', { class: 'msg', text: 'Only the server\u2019s administrators can check guides.' })); return; }
    document.title = 'Guide check \u00b7 Stingray';
    return Promise.all([get('/Stingray/GuideCheck/Reports'),
      get('/LiveTv/Channels' + qs({ userId: state.userId, limit: 5000, enableImages: false, fields: 'Tags' }))]).then(function (r) {
      var reports = (r[0] && r[0].Reports) || [];
      var channels = ((r[1] && r[1].Items) || []).filter(function (c) {
        return !(c.Tags || []).some(function (t) { return String(t).toLowerCase() === 'adult'; });
      }).sort(function (a, b) { return (parseFloat(a.Number) || 0) - (parseFloat(b.Number) || 0); });
      clear(main);
      main.appendChild(el('h1', { text: 'Guide check' }));
      main.appendChild(el('p', { class: 'sub', text: 'When a channel\u2019s guide doesn\u2019t match what\u2019s on, compare a still from the stream with what each guide says is on now, and pick the one that matches. Viewers can report a channel from the TV (Wrong guide? in the player\u2019s buttons).' }));
      var panel = el('div', { class: 'card', id: 'gc-panel', hidden: true });
      var list = el('div', { class: 'card' }, el('h2', { text: 'Reported by viewers' }));
      if (!reports.length) list.appendChild(el('p', { class: 'muted', text: 'No reports.' }));
      reports.forEach(function (rep) {
        var row = el('div', { class: 'row' },
          el('span', { text: (rep.Number ? rep.Number + ' ' : '') + rep.Name + ' \u00b7 ' + rep.Count + ' report' + (rep.Count === 1 ? '' : 's') + ' (' + (rep.Users || []).join(', ') + ')' }),
          el('button', { class: 'primary', onclick: function () { check(rep.ChannelId); } }, 'Check'),
          el('button', { onclick: function () { del('/Stingray/GuideCheck/Reports/' + rep.ChannelId).then(function () { row.remove(); }, fail); } }, 'Dismiss'));
        list.appendChild(row);
      });
      var pick = el('select', { 'aria-label': 'Channel' }, [el('option', { value: '', text: 'Choose a channel\u2026' })].concat(channels.map(function (c) {
        return el('option', { value: c.Id, text: (c.Number ? c.Number + ' ' : '') + c.Name });
      })));
      var any = el('div', { class: 'card' }, el('h2', { text: 'Check any channel' }), el('div', { class: 'row' }, pick,
        el('button', { class: 'primary', onclick: function () { if (pick.value) check(pick.value); } }, 'Check')));
      add(main, [list, any, panel]);

      function check(id) {
        var name = (channels.filter(function (c) { return c.Id === id; })[0] || {}).Name || 'Channel';
        panel.hidden = false;
        clear(panel);
        panel.appendChild(el('h2', { text: name }));
        var still = el('div', { class: 'gc-still muted', text: 'Taking a still from the stream (up to a minute)\u2026' });
        var body = el('div', { text: 'Reading the guides\u2026', class: 'muted' });
        add(panel, [still, body]);
        panel.scrollIntoView({ behavior: 'smooth' });
        fetch(BASE + '/Stingray/GuideCheck/' + id + '/Still', { headers: { 'Authorization': authHeader() } }).then(function (res) {
          if (!res.ok) throw new Error('none');
          return res.blob();
        }).then(function (b) {
          clear(still); still.classList.remove('muted');
          still.appendChild(el('img', { src: URL.createObjectURL(b), alt: 'A still from ' + name + ' now', class: 'gc-img' }));
        }, function () { still.textContent = 'No picture from the stream right now (it may be off the air, or every provider connection is in use).'; });
        get('/Stingray/GuideCheck/' + id).then(function (r) {
          clear(body); body.classList.remove('muted');
          if (r.Error) { body.appendChild(el('p', { class: 'msg', text: r.Error })); return; }
          if (r.Network) body.appendChild(el('p', { class: 'sub', text: 'Stingray Line-up reads this channel as ' + r.Network + '.' }));
          var chosen = null;
          var table = el('table', { class: 'gc-table' }, el('thead', {}, el('tr', {}, ['', 'Guide', 'Feed', 'On now', 'Next', 'From'].map(function (h) { return el('th', { text: h }); }))));
          var tb = el('tbody');
          (r.Candidates || []).forEach(function (c) {
            var radio = el('input', { type: 'radio', name: 'gc-guide', value: c.Id, 'aria-label': c.Name + ' from ' + c.Source });
            if (c.Current) { radio.checked = true; chosen = c.Id; }
            radio.addEventListener('change', function () { chosen = c.Id; });
            tb.appendChild(el('tr', { class: c.Current ? 'gc-current' : '' }, el('td', {}, radio),
              el('td', { text: c.Name + (c.Current ? ' (in use)' : '') }), el('td', { text: c.Feed === 'west' ? 'West' : 'East' }),
              el('td', { text: c.Now || '\u2014' }), el('td', { text: c.Next || '\u2014' }), el('td', { text: c.Source })));
          });
          table.appendChild(tb);
          body.appendChild(table);
          if (!(r.Candidates || []).length) body.appendChild(el('p', { class: 'muted', text: 'No guide entries found for this channel.' }));
          body.appendChild(el('div', { class: 'actions' }, el('button', { class: 'primary', onclick: function () {
            if (!chosen) return;
            post('/Stingray/GuideCheck/' + id + '/Use' + qs({ guide: chosen })).then(function (res) { toast(res.Error || res.Message); if (!res.Error) route(); }, fail);
          } }, 'Use this guide')));
        }, function (e) { body.textContent = e.message || 'The guide check failed.'; });
      }
    });
  };

  VIEWS.get = function (main) {
    return get('/Stingray/Get/Info').then(function (g) {
      clear(main);
      if (!g || !g.Enabled) { main.appendChild(el('p', { class: 'empty', text: 'Your server’s owner hasn’t switched this on.' })); return; }
      var steps = function (items) { return el('div', { class: 'card' }, el('ol', null, items.map(function (x) { return el('li', null, x); }))); };
      var kbd = function (t) { return el('kbd', { text: t }); };
      var copy = function (text) {
        return el('div', { class: 'cmd' }, el('pre', { text: text }), el('button', { onclick: function () {
          (navigator.clipboard ? navigator.clipboard.writeText(text) : Promise.reject()).then(function () { toast('Copied.'); }, function () { toast('Select the text and copy it.'); });
        } }, 'Copy'));
      };
      main.appendChild(el('div', { class: 'get' },
        el('h2', { text: 'Stingray for Roku' }),
        el('p', { class: 'lead' }, 'Watch ', el('b', { text: g.ServerName }), ' on a Roku with a living-room look, a channel guide, recordings and more. It opens on ', el('b', { text: g.Address }), ', so there’s nothing to type but your Jellyfin sign-in.'),
        el('p', { class: 'sub', text: 'Stingray isn’t in Roku’s store: it goes on your Roku in developer mode, which takes about five minutes once. After that it updates itself from this server.' }),
        el('h3', { text: '1. Turn on developer mode' }),
        steps([
          ['On the Roku remote press ', kbd('Home'), ' 3 times, ', kbd('Up'), ' 2 times, then ', kbd('Right'), ' ', kbd('Left'), ' ', kbd('Right'), ' ', kbd('Left'), ' ', kbd('Right'), '.'],
          ['Choose ', el('b', { text: 'Enable installer and restart' }), ', agree, and ', el('b', { text: 'choose a password' }), '. Write it down: you need it to install Stingray and for updates.'],
          ['Note the address the screen shows, such as ', el('code', { text: 'http://192.168.1.50' }), '. (Later: Roku ', el('b', { text: 'Settings > Network > About' }), '.)']
        ]),
        el('h3', { text: '2. Install it from here' }),
        g.Version ? installForm(g) : null,
        el('h3', { text: 'Or download it and upload it yourself' }),
        g.Version ? el('p', null, el('a', { class: 'button', href: g.Download, download: 'stingray.zip', text: 'Download Stingray ' + g.Version }))
          : el('p', { class: 'msg' }, 'This server has no copy of Stingray to hand out yet. Try again later, or get it from ', el('a', { href: g.Repo + '/releases/latest', target: '_blank', rel: 'noopener', text: 'GitHub' }), '.'),
        el('p', { class: 'sub', text: 'On a computer or phone on the same Wi-Fi as the Roku.' }),
        el('h3', { text: 'Uploading it yourself' }),
        steps([
          'In a browser on that computer or phone, open the Roku’s address from step 1.',
          ['Sign in as ', el('code', { text: 'rokudev' }), ' with the password you chose.'],
          ['Press ', el('b', { text: 'Upload' }), ', pick the ', el('code', { text: 'stingray.zip' }), ' you downloaded, and press ', el('b', { text: 'Install' }), '. Stingray opens on the TV.']
        ]),
        el('h3', { text: g.QuickConnect ? '3. Sign in without typing' : '3. Sign in' }),
        g.QuickConnect ? steps([
          ['On the TV, choose ', el('b', { text: 'Quick Connect' }), ' on ' + g.ServerName + '’s sign-in. It shows a six-character code.'],
          ['On your phone or computer, open ', el('a', { href: g.Address, target: '_blank', rel: 'noopener', text: g.Address }), ', sign in, then your profile picture > ', el('b', { text: 'Quick Connect' }), ', and type the code.'],
          'The TV signs in. No password typed with the remote.'
        ]) : el('p', { text: 'Stingray opens on ' + g.ServerName + '’s sign-in: pick your name and type your password.' }),
        el('h3', { text: 'Or with one command' }),
        el('p', { class: 'sub' }, 'On a computer on the same network as the Roku. The script finds your Roku, asks for the developer password (it doesn’t keep it), and installs this server’s Stingray. ', el('a', { href: g.Scripts, target: '_blank', rel: 'noopener', text: 'Read the scripts first' }), ' if you like.'),
        el('p', null, el('b', { text: 'Mac or Linux' }), ' (Terminal):'), copy(g.Sh),
        el('p', null, el('b', { text: 'Windows' }), ' (PowerShell):'), copy(g.Ps),
        el('h3', { text: 'Afterwards' }),
        el('p', null, 'Stingray offers new versions itself when it starts, and ', el('b', { text: 'Settings > Profile & Notices > Update Stingray' }), ' checks any time. More about Stingray: ', el('a', { href: g.Repo, target: '_blank', rel: 'noopener', text: g.Repo }), '.'),
        androidSection(g, steps, kbd),
        el('p', { class: 'sub' }, 'To send someone here: ', el('code', { text: g.Address + '/Stingray/Get' }), ' (they sign in, then land on this page).')));
    });
  };

  // Stingray for Google TV, Android TV and Fire TV: installed once with the free Downloader app and a short address
  // typed with the remote; after that the app offers its own updates. Menu names vary between TVs, so the steps lean on
  // the TV's own prompt to allow Downloader rather than one settings path.
  function androidSection(g, steps, kbd) {
    var a = g.Android || {};
    return el('div', null,
      el('h2', { text: 'Stingray for Google TV, Android TV and Fire TV' }),
      el('p', { class: 'lead' }, 'The same Stingray on an Android TV box or TV, a Google TV (such as an Onn or a Chromecast) or a Fire TV. It isn’t in their stores yet: it goes on with the free ', el('b', { text: 'Downloader' }), ' app, once, in about five minutes. After that it updates itself from this server.'),
      a.Version ? null : el('p', { class: 'msg' }, 'This server has no copy of Stingray for Android TV to hand out yet. Try again later, or get it from ', el('a', { href: 'https://github.com/sudoicezen/stingray-androidtv/releases/latest', target: '_blank', rel: 'noopener', text: 'GitHub' }), '.'),
      el('h3', { text: '1. Get Downloader' }),
      steps([
        ['On a ', el('b', { text: 'Google TV or Android TV' }), ': open the Google Play Store (Apps), search for ', el('b', { text: 'Downloader' }), ' (by AFTVnews) and install it.'],
        ['On a ', el('b', { text: 'Fire TV' }), ': search for ', el('b', { text: 'Downloader' }), ' and install it. Then go to ', el('b', { text: 'Settings > My Fire TV > About' }), ' and select the device name ', el('b', { text: '7 times' }), ' until it says you’re a developer; back out to ', el('b', { text: 'My Fire TV > Developer options > Install unknown apps' }), ' and turn on Downloader.']
      ]),
      el('h3', { text: '2. Open this address in Downloader' }),
      el('p', null, 'In Downloader’s address box, type this with the remote and press ', kbd('Go'), ':'),
      el('p', null, el('code', { class: 'big', text: a.Short || (g.Address + '/tv') })),
      el('p', { class: 'sub' }, 'If Downloader just says ', el('b', { text: 'Connecting…' }), ' and never loads (some TVs won’t let it reach a server at home), get it from GitHub instead: type ', el('code', { text: 'github.com/sudoicezen/stingray-androidtv/releases' }), ', press ', kbd('Go'), ', and select ', el('b', { text: 'stingray-androidtv.apk' }), ' under the newest release. It’s the same app.'),
      steps([
        ['Downloader fetches Stingray ' + (a.Version || '') + ' from this server. Press ', el('b', { text: 'Install' }), '.'],
        ['If the TV says it isn’t allowed to install apps from Downloader, choose ', el('b', { text: 'Settings' }), ', turn Downloader on, press ', kbd('Back'), ' and Install again. (If it doesn’t offer to: ', el('b', { text: 'Settings > Apps > Security & restrictions > Unknown sources' }), ', or ', el('b', { text: 'Settings > Privacy > Security & restrictions' }), ', depending on the TV.)'],
        ['Press ', el('b', { text: 'Open' }), '. You can delete the download when Downloader asks; Stingray stays.']
      ]),
      el('h3', { text: '3. Sign in' }),
      el('p', null, 'Stingray finds ' + g.ServerName + ' on your Wi-Fi by itself. ' + (g.QuickConnect ? 'Choose Quick Connect and approve the code from your phone or computer, as for the Roku above.' : 'Pick your name and type your password.')),
      el('h3', { text: 'Afterwards' }),
      el('p', null, 'When this server has a newer Stingray for Android TV, the app offers it as it starts: press ', el('b', { text: 'Update' }), ' and confirm. Android asks you to confirm each update; that’s Android’s rule, not ours.'),
      el('p', { class: 'sub' }, 'Not every Fire TV can: the newest Fire TV sticks (Fire TV Stick 4K Select and later, on Amazon’s Vega OS) can’t run Android apps at all. Or download the app yourself: ', a.Version ? el('a', { href: a.Download, download: 'stingray-androidtv.apk', text: 'stingray-androidtv.apk (' + a.Version + ')' }) : 'not available yet', '.'));
  }

  // Sends Stingray to a Roku on the same network as this browser: the page fetches this server's Stingray (it opens
  // on this server), puts it in a form and posts it to the Roku's own Development Application Installer in a new tab.
  // The Roku asks for its login there (rokudev and the developer password); nothing about it passes through here.
  function installForm(g) {
    var key = 'stingray.web.roku';
    var ip = el('input', { inputmode: 'decimal', placeholder: '192.168.1.50', value: store.getItem(key) || '', style: 'width:180px', 'aria-label': 'Your Roku’s address' });
    var status = el('p', { class: 'sub' });
    var file = el('input', { type: 'file', name: 'archive', hidden: true });
    var form = el('form', { method: 'post', enctype: 'multipart/form-data', target: '_blank', hidden: true },
      el('input', { type: 'hidden', name: 'mysubmit', value: 'Install' }), file);
    var button = el('button', { class: 'primary', onclick: function () {
      var addr = ip.value.trim().replace(/^https?:\/\//i, '').replace(/\/.*$/, '');
      if (!/^(\d{1,3}\.){3}\d{1,3}(:\d+)?$/.test(addr)) { status.textContent = 'Type the address the Roku shows in developer mode, such as 192.168.1.50.'; return; }
      if (typeof DataTransfer === 'undefined') { status.textContent = 'This browser can’t send files this way. Use the download below instead.'; return; }
      store.setItem(key, addr);
      // A new tab opened now, in the click, isn't blocked as a pop-up; the form fills it once the app is here
      var tab = 'roku-' + Date.now();
      var w = window.open('about:blank', tab);
      button.disabled = true; status.textContent = 'Getting Stingray ' + g.Version + ' from this server…';
      fetch(g.Download).then(function (r) { if (!r.ok) throw new Error('The server said ' + r.status + '.'); return r.blob(); }).then(function (blob) {
        var dt = new DataTransfer();
        dt.items.add(new File([blob], 'stingray.zip', { type: 'application/zip' }));
        file.files = dt.files;
        form.action = 'http://' + addr + '/plugin_install';
        form.target = w ? tab : '_blank';
        form.submit();
        status.textContent = 'Sent to the Roku. In the new tab, sign in as rokudev with your Roku’s developer password; it says “Install Success” and Stingray opens on the TV.';
      }).catch(function (e) { if (w) w.close(); status.textContent = 'Couldn’t get the app: ' + e.message; })
        .then(function () { button.disabled = false; });
    } }, 'Install on my Roku');
    return el('div', { class: 'card' },
      el('p', null, 'On a phone or computer on the ', el('b', { text: 'same Wi-Fi as the Roku' }), ', type the address the Roku showed in step 1 and press Install.'),
      el('div', { class: 'row' }, ip, button), status, form,
      el('p', { class: 'sub', style: 'font-size:13px', text: 'Your browser may warn that the Roku’s page isn’t secure (Rokus only speak plain http): choose to continue. It may also ask to allow this page to reach devices on your network: allow it. If nothing works, use the download below.' }));
  }

  // Installable as an app (Chrome: Install app; Safari: Add to Home Screen). Needs https (or this computer).
  if ('serviceWorker' in navigator && (location.protocol === 'https:' || location.hostname === 'localhost')) {
    navigator.serviceWorker.register(BASE + '/Stingray/Companion/sw.js', { scope: BASE + '/Stingray/' }).catch(function () {});
  }

  // ---- Go --------------------------------------------------------------------------------------------------

  if (loadSaved()) start(); else showSignIn();
})();
