/* Seerr Requests (Claw.Emby.SeerrRequests) - web client inject, v__PLUGIN_VERSION__
 * Adds "Request this now" to the "..." menu of trailers and of movies/shows that are not already in this library.
 * Uses Emby's extension point itemmanager.registerCommandSource(). Plain ES5, one global: window.__clawSeerrRequests. */
(function () {
  "use strict";
  if (window.__clawSeerrRequests) return;

  var CMD = "claw-seerr-request";
  var PLAY_CMD = "claw-seerr-play-owned";
  var WAIT_MS = 500, WAIT_MAX = 240;
  var state = { enabled: true, canRequest: true, infoAt: 0, registered: false };
  var ownedMem = {};

  function api() { return window.ApiClient || null; }
  function unwrap(m) { return m && m.__esModule && ("default" in m) ? m["default"] : m; }
  function importModule(path) {
    if (!window.Emby || typeof window.Emby.importModule !== "function") return Promise.reject(new Error("no module loader"));
    return window.Emby.importModule(path).then(unwrap);
  }
  function url(path, q) { return api().getUrl("ClawSeerrRequests/" + path, q || {}); }
  function getJSON(path, q) { return api().getJSON(url(path, q)); }
  function post(path, data) {
    return api().ajax({ type: "POST", url: url(path, data || {}), dataType: "json" });
  }
  function errorText(err) {
    if (!err) return Promise.resolve("Request failed.");
    if (typeof err === "string") return Promise.resolve(err);
    if (err.text && typeof err.text === "function") {
      return err.text().then(function (t) { t = String(t || "").replace(/<[^>]*>/g, " ").replace(/\s+/g, " ").trim(); return t || ("Request failed (" + (err.status || "?") + ")."); },
        function () { return "Request failed (" + (err.status || "?") + ")."; });
    }
    return Promise.resolve(err.message || "Request failed.");
  }
  function esc(s) {
    return String(s == null ? "" : s).replace(/[&<>"']/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c];
    });
  }

  function typ(item, field) {
    if (!item) return "";
    var lower = field.charAt(0).toLowerCase() + field.slice(1);
    var v = item[field];
    if (v == null || v === "") v = item[lower];
    return v == null ? "" : String(v);
  }
  function eqi(a, b) {
    return String(a || "").toLowerCase() === String(b || "").toLowerCase();
  }
  function isRemotePath(path) {
    if (!path) return false;
    var p = String(path).trim().toLowerCase();
    return p.indexOf("http://") === 0 || p.indexOf("https://") === 0;
  }
  function isTrailer(item) {
    if (!item) return false;
    var t = typ(item, "Type");
    if (eqi(t, "Trailer") || eqi(t, "ChannelVideoItem")) return true;
    var ex = typ(item, "ExtraType");
    if (eqi(ex, "Trailer") || eqi(ex, "TrailerOf")) return true;
    return !!typ(item, "ChannelId");
  }
  function isMovieOrShow(item) {
    var t = typ(item, "Type");
    return eqi(t, "Movie") || eqi(t, "Series") || eqi(t, "Season");
  }
  function hasLocalMedia(item) {
    if (!item) return false;
    if (eqi(typ(item, "LocationType"), "Virtual")) return false;
    var path = typ(item, "Path");
    if (path && !isRemotePath(path)) return true;
    if (item.MediaSources && item.MediaSources.length) {
      for (var i = 0; i < item.MediaSources.length; i++) {
        var ms = item.MediaSources[i];
        var p = ms ? (ms.Path || ms.path || "") : "";
        if (p && !isRemotePath(p)) return true;
      }
      return false;
    }
    if (item.MediaSourceCount > 0 && !isRemotePath(path)) return true;
    return false;
  }
  function isUnownedMovieOrShow(item) {
    return isMovieOrShow(item) && !isTrailer(item) && !hasLocalMedia(item);
  }
  function itemEligible(item) {
    return !!(item && item.Id && (isTrailer(item) || isUnownedMovieOrShow(item)));
  }

  function css() {
    if (document.getElementById("claw-sr-css")) return;
    var s = document.createElement("style"); s.id = "claw-sr-css";
    s.textContent =
      ".claw-sr-modal{position:fixed;top:0;right:0;bottom:0;left:0;background:rgba(0,0,0,.55);z-index:2147483000;display:-webkit-flex;display:flex;-webkit-align-items:center;align-items:center;-webkit-justify-content:center;justify-content:center;-webkit-overflow-scrolling:touch}" +
      ".claw-sr-dlg{background:#202020;color:#eee;border-radius:.5em;padding:1.2em 1.4em;max-width:28em;width:92vw;box-shadow:0 1em 3em rgba(0,0,0,.6)}" +
      ".claw-sr-dlg h3{margin:.1em 0 .35em;font-size:1.15em}.claw-sr-dlg .sub{opacity:.7;margin:0 0 .8em;font-size:.92em}" +
      ".claw-sr-pill{display:inline-block;font-size:.8em;padding:.08em .5em;border-radius:.3em;background:rgba(128,128,128,.22);margin-left:.4em}" +
      ".claw-sr-pill.ok{background:rgba(82,181,75,.2);color:#9ad895}.claw-sr-pill.pending{background:rgba(224,160,48,.2);color:#e0a030}" +
      ".claw-sr-pill.req{background:rgba(80,140,224,.2);color:#8cb4f0}.claw-sr-pill.bad{background:rgba(224,80,80,.2);color:#f0a0a0}" +
      ".claw-sr-msg{margin:.4em 0 .7em;font-size:.92em}.claw-sr-msg.err{color:#e05050}.claw-sr-msg.ok{color:#52b54b}" +
      ".claw-sr-seasons{margin:.4em 0 .8em;max-height:14em;overflow:auto;border:1px solid rgba(128,128,128,.25);border-radius:.35em;padding:.4em .6em}" +
      ".claw-sr-seasons label{display:flex;gap:.5em;align-items:center;padding:.2em 0}" +
      ".claw-sr-mode{margin:.3em 0 .5em;display:flex;gap:1em;flex-wrap:wrap}" +
      ".claw-sr-btns{display:flex;justify-content:flex-end;gap:.5em;margin-top:1em}" +
      ".claw-sr-btn{font:inherit;color:inherit;cursor:pointer;background:rgba(128,128,128,.2);border:1px solid rgba(128,128,128,.4);border-radius:.3em;padding:.4em .9em}" +
      ".claw-sr-btn.pri{background:#52b54b;border-color:#52b54b;color:#fff}.claw-sr-btn[disabled]{opacity:.45;cursor:default}";
    document.head.appendChild(s);
  }
  function pillClass(st) {
    if (st === "Available") return "ok";
    if (st === "Pending") return "pending";
    if (st === "Requested" || st === "Partially available") return "req";
    if (st === "Declined" || st === "Blocklisted") return "bad";
    return "";
  }
  function closeModal() {
    var m = document.querySelector(".claw-sr-modal");
    if (m && m.parentNode) m.parentNode.removeChild(m);
  }

  function chosenSeasons(dlg, status) {
    if (!status || status.MediaType !== "tv") return "";
    var all = dlg.querySelector('input[name="claw-sr-mode"][value="all"]');
    if (all && all.checked) return "all";
    var nums = [];
    Array.prototype.forEach.call(dlg.querySelectorAll(".claw-sr-season:checked"), function (c) { nums.push(c.value); });
    return nums.join(",");
  }

  function inLibrary(status) {
    return !!(status && (status.InLibrary || status.inLibrary) && (status.OwnedItemId || status.ownedItemId));
  }
  function ownedId(status) { return status ? (status.OwnedItemId || status.ownedItemId) : null; }
  function ownedType(status) { return status ? (status.OwnedType || status.ownedType || "Movie") : "Movie"; }
  function playLabel(status) {
    return /^series$/i.test(ownedType(status)) ? "Play series" : "Play movie";
  }
  function noteStatus(id, status) {
    if (id) ownedMem[id] = status || null;
  }
  function goToOwned(status) {
    var id = ownedId(status);
    if (!id) return;
    closeModal();
    var item = { Id: id, Type: ownedType(status), ServerId: status.OwnedServerId || status.ownedServerId };
    try {
      if (window.Emby && window.Emby.Page && typeof window.Emby.Page.showItem === "function") {
        window.Emby.Page.showItem(item);
        return;
      }
    } catch (e) { /* fall through */ }
    var hash = "#/item?id=" + encodeURIComponent(id);
    if (window.location) window.location.hash = hash;
  }
  function prefetchOwned(item) {
    if (!item || !item.Id || !isTrailer(item) || Object.prototype.hasOwnProperty.call(ownedMem, item.Id) || !api()) return;
    getJSON("ItemStatus", { Id: item.Id }).then(function (st) { noteStatus(item.Id, st); }, function () { noteStatus(item.Id, null); });
  }

  function renderDialog(status) {
    css();
    closeModal();
    var owned = inLibrary(status);
    var heading = owned ? "In your library" : "Request this now";
    var title = (status.Title || "This title") + (status.Year ? " (" + status.Year + ")" : "");
    var st = status.Status && status.Status !== "None" ? status.Status : "";
    var html = '<div class="claw-sr-dlg" role="dialog" aria-label="' + heading + '"><h3>' + heading + '</h3>' +
      '<div class="sub">' + esc(title) + (st ? ' <span class="claw-sr-pill ' + pillClass(st) + '">' + esc(st) + "</span>" : "") + "</div>";
    if (status.Message) html += '<div class="claw-sr-msg ' + (status.CanRequest && !owned ? "" : (owned ? "" : "err")) + '">' + esc(status.Message) + "</div>";
    if (!owned && status.MediaType === "tv" && status.Seasons && status.Seasons.length) {
      var suggest = status.SuggestedSeason;
      html += '<div class="claw-sr-mode">' +
        '<label><input type="radio" name="claw-sr-mode" value="all"' + (!suggest ? " checked" : "") + " /> All seasons</label>" +
        '<label><input type="radio" name="claw-sr-mode" value="pick"' + (suggest ? " checked" : "") + " /> Choose seasons</label></div>";
      html += '<div class="claw-sr-seasons">';
      status.Seasons.forEach(function (s) {
        var disabled = !s.CanRequest;
        var checked = !disabled && (suggest ? s.SeasonNumber === suggest : false);
        html += '<label><input type="checkbox" class="claw-sr-season" value="' + s.SeasonNumber + '"' + (disabled ? " disabled" : "") + (checked ? " checked" : "") + " /> " +
          esc(s.Name || ("Season " + s.SeasonNumber)) +
          (s.Status && s.Status !== "None" ? ' <span class="claw-sr-pill ' + pillClass(s.Status) + '">' + esc(s.Status) + "</span>" : "") +
          "</label>";
      });
      html += "</div>";
    }
    html += '<div class="claw-sr-btns"><button type="button" class="claw-sr-btn claw-sr-cancel">Cancel</button>';
    if (owned) html += '<button type="button" class="claw-sr-btn pri claw-sr-play">' + esc(playLabel(status)) + "</button>";
    else html += '<button type="button" class="claw-sr-btn pri claw-sr-send"' + (status.CanRequest ? "" : " disabled") + ">Request</button>";
    html += "</div></div>";
    var modal = document.createElement("div");
    modal.className = "claw-sr-modal";
    modal.innerHTML = html;
    document.body.appendChild(modal);
    var dlg = modal.querySelector(".claw-sr-dlg");
    function setMode() {
      var pick = dlg.querySelector('input[name="claw-sr-mode"][value="pick"]');
      var box = dlg.querySelector(".claw-sr-seasons");
      if (box) box.style.opacity = pick && pick.checked ? "1" : ".55";
    }
    Array.prototype.forEach.call(dlg.querySelectorAll('input[name="claw-sr-mode"]'), function (r) { r.addEventListener("change", setMode); });
    setMode();
    dlg.querySelector(".claw-sr-cancel").addEventListener("click", closeModal);
    modal.addEventListener("click", function (e) { if (e.target === modal) closeModal(); });
    var playBtn = dlg.querySelector(".claw-sr-play");
    if (playBtn) playBtn.addEventListener("click", function () { goToOwned(status); });
    var sendBtn = dlg.querySelector(".claw-sr-send");
    if (sendBtn) sendBtn.addEventListener("click", function () {
      if (!status.CanRequest) return;
      var btn = dlg.querySelector(".claw-sr-send");
      btn.disabled = true;
      var seasons = chosenSeasons(dlg, status);
      post("Request", { Id: status._itemId, Seasons: seasons }).then(function (res) {
        var msg = dlg.querySelector(".claw-sr-msg");
        if (!msg) { msg = document.createElement("div"); msg.className = "claw-sr-msg"; dlg.insertBefore(msg, dlg.querySelector(".claw-sr-btns")); }
        msg.textContent = (res && res.Detail) || (res && res.Ok ? "Requested." : "Request failed.");
        msg.className = "claw-sr-msg " + (res && res.Ok ? "ok" : "err");
        if (res && res.Ok) setTimeout(closeModal, 1200);
        else btn.disabled = false;
      }, function (err) {
        return errorText(err).then(function (t) {
          var msg = dlg.querySelector(".claw-sr-msg");
          if (!msg) { msg = document.createElement("div"); msg.className = "claw-sr-msg err"; dlg.insertBefore(msg, dlg.querySelector(".claw-sr-btns")); }
          msg.textContent = t; msg.className = "claw-sr-msg err"; btn.disabled = false;
        });
      });
    });
    return modal;
  }

  function openRequest(items) {
    var item = items && items[0];
    if (!item) return Promise.reject("noitems");
    return getJSON("ItemStatus", { Id: item.Id }).then(function (st) {
      st = st || {};
      st._itemId = item.Id;
      noteStatus(item.Id, st);
      renderDialog(st);
      return { command: inLibrary(st) ? PLAY_CMD : CMD, status: st };
    }, function (err) {
      return errorText(err).then(function (t) {
        renderDialog({ Title: item.Name, CanRequest: false, Message: t, _itemId: item.Id });
        return { command: CMD, error: t };
      });
    });
  }

  var source = {
    getCommands: function (options) {
      options = options || {};
      var items = options.items || (options.item ? [options.item] : []);
      loadInfo(false);
      if (!state.enabled || !items.length) return [];
      for (var i = 0; i < items.length; i++) prefetchOwned(items[i]);
      var allOwned = true;
      for (var j = 0; j < items.length; j++) {
        var st = ownedMem[items[j].Id];
        if (!(st && inLibrary(st))) { allOwned = false; break; }
      }
      if (allOwned) return [{ name: "In your library", id: PLAY_CMD, icon: "play_arrow" }];
      if (!state.canRequest) return [];
      for (var k = 0; k < items.length; k++) if (!itemEligible(items[k])) return [];
      return [{ name: "Request this now", id: CMD, icon: "add_to_queue" }];
    },
    executeCommand: function (command, items) {
      var id = command && typeof command === "object" ? (command.id || command.Id) : command;
      if (id !== CMD && id !== PLAY_CMD) return Promise.reject("nocommands");
      if (items && items.length == null && (items.Id || items.id)) items = [items];
      return openRequest(items).then(null, function (err) {
        return errorText(err).then(function (t) {
          var item = items && items[0];
          renderDialog({ Title: item && item.Name, CanRequest: false, Message: t || "Couldn't open the request dialog.", _itemId: item && item.Id });
          return { command: CMD, error: t };
        });
      });
    }
  };

  // ---- sign-in gate -------------------------------------------------------------------------
  // Info / Overrides must not be requested before the web client is signed in (access token + current user): a call
  // made from the login screen or with an expired token is a 401 in the server log, which login-security tools count
  // as an attack strike. Waiting is local only (no network): a once-a-second check plus every viewshow, no retry loop.
  function authReady() {
    try {
      var c = api();
      if (!c || typeof c.accessToken !== "function" || typeof c.getCurrentUserId !== "function") return false;
      return !!(c.accessToken() && c.getCurrentUserId());
    } catch (e) { return false; }
  }
  var authWaiters = [], authTimer = null, authPolls = 0;
  function authFlush() {
    if (!authReady()) return false;
    if (authTimer) { clearInterval(authTimer); authTimer = null; }
    var q = authWaiters; authWaiters = [];
    for (var i = 0; i < q.length; i++) { try { q[i].fn(); } catch (e) { /* ignore */ } }
    return true;
  }
  // Runs fn once when signed in. One waiter per key, so repeated menu opens before sign-in queue a single call.
  function whenAuthed(key, fn) {
    if (authReady()) { fn(); return; }
    for (var i = 0; i < authWaiters.length; i++) if (authWaiters[i].key === key) return;
    authWaiters.push({ key: key, fn: fn });
    if (authTimer) return;
    authPolls = 0;
    authTimer = setInterval(function () {
      authPolls++;
      if (authFlush()) return;
      if (authPolls > 1800) { clearInterval(authTimer); authTimer = null; authWaiters = []; } // give up after 30 minutes
    }, 1000);
  }
  document.addEventListener("viewshow", function () { if (authWaiters.length) authFlush(); }, true);

  function loadInfo(force) {
    if (!api() || (!force && Date.now() - state.infoAt < 30000)) return Promise.resolve(state.enabled);
    if (!authReady()) { whenAuthed("info", function () { loadInfo(true); }); return Promise.resolve(state.enabled); }
    state.infoAt = Date.now();
    return getJSON("Info").then(function (r) {
      state.enabled = !(r && r.Enabled === false);
      state.canRequest = !r || r.CanRequest !== false;
      return state.enabled;
    }, function () { return state.enabled; });
  }

  function register() {
    return importModule("./modules/common/itemmanager/itemmanager.js").then(function (im) {
      if (!im || typeof im.registerCommandSource !== "function") throw new Error("itemmanager has no registerCommandSource");
      if (!state.registered) { im.registerCommandSource(source); state.registered = true; }
      loadInfo(true);
      return true;
    });
  }
  function boot(tries) {
    if (window.Emby && typeof window.Emby.importModule === "function") {
      register().then(null, function (e) { if (window.console) console.warn("Seerr Requests: menu not registered", e); });
      return;
    }
    if (tries >= WAIT_MAX) return;
    setTimeout(function () { boot(tries + 1); }, WAIT_MS);
  }

  window.__clawSeerrRequests = {
    version: "__PLUGIN_VERSION__",
    command: CMD,
    playCommand: PLAY_CMD,
    source: source,
    state: state,
    noteStatus: noteStatus,
    inLibrary: inLibrary,
    goToOwned: goToOwned,
    itemEligible: itemEligible,
    isTrailer: isTrailer,
    isUnownedMovieOrShow: isUnownedMovieOrShow,
    hasLocalMedia: hasLocalMedia,
    openRequest: openRequest,
    renderDialog: renderDialog,
    chosenSeasons: chosenSeasons,
    loadInfo: loadInfo
  };
  boot(0);
})();
