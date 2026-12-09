// IPTV Channel Mapper 1.5: Health tab + General tab against a mock API, FAKE data only.
const puppeteer = require(process.env.PUPPETEER || '/workspace/jstest/node_modules/puppeteer-core');
const fs = require('fs'), path = require('path');
const W = path.resolve(__dirname, '../../Web');
const SHOT = process.env.SHOTDIR || path.join(__dirname, 'shots');
fs.mkdirSync(SHOT, { recursive: true });
let fails = 0, passes = 0; const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); c ? passes++ : fails++; };
const health = {
  Settings: { DiffEnabled: true, DiffTime: '03:00', ScanEnabled: true, ScanTime: '04:00', OnlyWhenIdle: true, AppendOfflineMarker: true, OfflineMarker: ' [Offline]', FfprobeFallback: true,
    EmailEnabled: true, SendWhenNoChanges: false, SmtpHost: 'smtp-relay.gmail.com', SmtpPort: 587, StartTls: true, SmtpUsername: '', HasSmtpPassword: false,
    EmailFrom: 'emby@example.com', EmailTo: 'alerts@example.com' },
  Tuners: [
    { TunerHostId: 'aaaa1111aaaa1111aaaa1111aaaa1111', Name: 'Provider A', SourceHost: 'm3u.example-a.com', Enabled: true, Slots: 2, GapSeconds: 5, TimeoutSeconds: 10, FailureThreshold: 2 },
    { TunerHostId: 'bbbb2222bbbb2222bbbb2222bbbb2222', Name: 'Provider B', SourceHost: 'm3u.example-b.com', Enabled: true, Slots: 1, GapSeconds: 5, TimeoutSeconds: 10, FailureThreshold: 2 },
    { TunerHostId: 'cccc3333cccc3333cccc3333cccc3333', Name: 'Provider C', SourceHost: 'lists.example-c.org', Enabled: true, Slots: 1, GapSeconds: 5, TimeoutSeconds: 10, FailureThreshold: 2 } ],
  Results: [
    { ChannelName: 'News One HD', TunerName: 'Provider A', Status: 'Online', LastCheckUtc: '2026-12-09T09:02:11Z', ConsecutiveFails: 0, Reason: 'MPEG-TS sync 99/99' },
    { ChannelName: 'Sports Central', TunerName: 'Provider A', Status: 'Online', LastCheckUtc: '2026-12-09T09:02:18Z', ConsecutiveFails: 0, Reason: 'MPEG-TS sync 99/99' },
    { ChannelName: 'Movie Classics', TunerName: 'Provider A', Status: 'Offline', LastCheckUtc: '2026-12-09T09:02:25Z', ConsecutiveFails: 3, Reason: 'HTTP 404' },
    { ChannelName: 'Kids Channel', TunerName: 'Provider B', Status: 'Failing', LastCheckUtc: '2026-12-09T09:03:02Z', ConsecutiveFails: 1, Reason: 'timeout (no response)' },
    { ChannelName: 'Documentary Plus', TunerName: 'Provider B', Status: 'Online', LastCheckUtc: '2026-12-09T09:03:09Z', ConsecutiveFails: 0, Reason: 'redirect -> MPEG-TS' },
    { ChannelName: 'Regional TV 1', TunerName: 'Provider C', Status: 'Offline', LastCheckUtc: '2026-12-09T09:03:40Z', ConsecutiveFails: 2, Reason: 'HLS master OK, variant playlist HTTP 403' },
    { ChannelName: 'Regional TV 2', TunerName: 'Provider C', Status: 'Online', LastCheckUtc: '2026-12-09T09:03:47Z', ConsecutiveFails: 0, Reason: 'HLS OK, segment: MPEG-TS' } ],
  History: [
    { DateUtc: '2026-12-09T08:00:05Z', Tuners: [
      { TunerName: 'Provider A', PreviousCount: 210, CurrentCount: 211, Added: [{ Name: 'Cooking Now' }], Removed: [] },
      { TunerName: 'Provider B', PreviousCount: 71, CurrentCount: 70, Added: [], Removed: [{ Name: 'Retro Music' }] },
      { TunerName: 'Provider C', PreviousCount: 28, CurrentCount: 28, Added: [], Removed: [] } ] },
    { DateUtc: '2026-12-08T08:00:03Z', Tuners: [
      { TunerName: 'Provider A', PreviousCount: 210, CurrentCount: 210, Baseline: true, Added: [], Removed: [] },
      { TunerName: 'Provider B', PreviousCount: 71, CurrentCount: 71, Baseline: true, Added: [], Removed: [] },
      { TunerName: 'Provider C', PreviousCount: 28, CurrentCount: 28, Baseline: true, Added: [], Removed: [] } ] } ],
  LastDiffSummary: 'IPTV lineup: 1 added, 1 removed', LastScanSummary: 'Health scan (scheduled) finished 2026-12-09 04:03', CurrentJob: null, Idle: true
};
const items = ['News One HD', 'Sports Central', 'Movie Classics', 'Kids Channel', 'Documentary Plus', 'Regional TV 1', 'Regional TV 2'].map((n, i) => ({ Id: 'c' + i, ManagementId: 'm_' + i, Name: n, ChannelNumber: String(i + 1), TunerName: 'IPTV', Disabled: false, SortIndexNumber: i, ImageTags: {} }));
const mock = 'window.__health = ' + JSON.stringify(health) + ';\nwindow.__posts = [];\nwindow.__items = ' + JSON.stringify(items) + ';\n' + [
"window.ApiClient = { accessToken: function(){return 't';}, getCurrentUserId: function(){return 'u1';}, serverAddress: function(){return 'http://emby';},",
"  getUrl: function (p, q) { var s = Object.keys(q || {}).map(function (k) { return k + '=' + encodeURIComponent(q[k]); }).join('&'); return p + (s ? '?' + s : ''); },",
"  getImageUrl: function(){return '';},",
"  getJSON: function (u) { var p = u.split('?')[0];",
"    if (p === 'IptvMapper/Channels') return Promise.resolve({ Rows: window.__items.map(function (c, i) { var tid = i < 3 ? 'aaaa1111aaaa1111aaaa1111aaaa1111' : (i < 5 ? 'bbbb2222bbbb2222bbbb2222bbbb2222' : 'cccc3333cccc3333cccc3333cccc3333'); var tn = i < 3 ? 'Provider A' : (i < 5 ? 'Provider B' : 'Provider C'); return { Key: tid + '|name:' + c.Name.toLowerCase().replace(/[^a-z0-9]/g, ''), ItemId: c.Id, ManagementId: c.ManagementId, TunerHostId: tid, TunerName: tn, Name: c.Name, ChannelNumber: c.ChannelNumber, M3uName: c.Name, M3uTags: ['Entertainment'], ItemTags: ['Entertainment'].concat(i === 2 ? ['Offline'] : []), InLibrary: true, InTunerCache: true, SortIndex: i }; }), Tuners: [], Warnings: [] });",
"    if (p === 'LiveTv/Manage/Channels') return Promise.resolve({ Items: window.__items, TotalRecordCount: window.__items.length });",
"    if (p === 'Items') return Promise.resolve({ Items: window.__items.map(function (c, i) { return { Id: c.Id, TagItems: [{ Name: 'Entertainment' }].concat(i === 2 ? [{ Name: 'Offline' }] : []) }; }) });",
"    if (p === 'LiveTv/ListingProviders' || p === 'LiveTv/ListingProviders/Available') return Promise.resolve([]);",
"    return Promise.resolve({}); },",
"  ajax: function (req) { var p = req.url.split('?')[0];",
"    if (req.type === 'POST') window.__posts.push({ path: p, data: req.data });",
"    if (p === 'IptvMapper/Health' || p === 'IptvMapper/Health/Settings') { if (req.type === 'POST' && req.data) { window.__lastSave = JSON.parse(req.data); } return Promise.resolve(window.__health); }",
"    if (p === 'IptvMapper/Health/RunDiff') return Promise.resolve({ Ok: true, Message: 'IPTV lineup: 0 added, 0 removed' });",
"    if (p === 'IptvMapper/Health/RunScan') return Promise.resolve({ Ok: true, Message: 'Health scan started.' });",
"    if (p === 'IptvMapper/Health/TestEmail') return Promise.resolve({ Ok: true, Message: 'Sent to alerts@example.com' });",
"    return Promise.resolve({}); },",
"  getInstalledPlugins: function () { return Promise.resolve([{ Id: 'e5b612ae-cad5-47e9-8fb3-27a029c220d3', Name: 'IPTV Channel Mapper', Version: '1.5.0.0' }]); }, getPluginConfiguration: function () { return Promise.resolve({ Enabled: true }); }, updatePluginConfiguration: function () { return Promise.resolve({}); } };",
"window.Dashboard = { showLoadingMsg: function(){}, hideLoadingMsg: function(){}, alert: function(){} };",
"window.require = function (d, cb) { cb && cb(function(){}); };",
"window.define = function (deps, f) { window.__View = f(); };"].join('\n');
const html = fs.readFileSync(path.join(W, 'config.html'), 'utf8');
const css = "@font-face{font-family:'Material Symbols Rounded';src:url(mi.woff2) format('woff2')}.md-icon{font-family:'Material Symbols Rounded'!important;font-feature-settings:'liga';font-style:normal;display:inline-block;line-height:1}" +
 "body{margin:0;background:#141414;color:#e8e8e8;font:14px 'Segoe UI',Roboto,Arial,sans-serif}.top{height:3.2em;background:#1c1c1c;display:flex;align-items:center;padding:0 1.5em;border-bottom:1px solid #2a2a2a}.top b{color:#52b54b;margin-right:.8em}" +
 ".main{padding:.5em 1.5em}button,select,input{font:inherit;color:inherit}button{background:#2a2a2a;border:1px solid #3a3a3a;border-radius:.25em;padding:.35em .8em}";
const page = '<!doctype html><html><head><meta charset="utf-8"><style>' + css + '</style><script>' + mock + '</script></head><body>' +
 '<div class="top"><b>emby</b> Server dashboard &rsaquo; IPTV Channel Mapper</div><div class="main">' + html + '</div>' +
 '<script src="' + require('url').pathToFileURL(path.join(W, 'config.js')).href + '"></script><script>var v=document.querySelector(".iptvMapperPage")||document.querySelector("[data-role=page]");new __View(v,{});v.dispatchEvent(new CustomEvent("viewshow"));</script></body></html>';
fs.writeFileSync(path.join(__dirname, 'health-page.html'), page);
const sleep = ms => new Promise(r => setTimeout(r, ms));
(async () => {
  const b = await puppeteer.launch({ executablePath: process.env.CHROME || '/usr/bin/google-chrome', args: ['--no-sandbox', '--allow-file-access-from-files'] });
  const p = await b.newPage(); const errs = []; p.on('pageerror', e => errs.push(e.message));
  await p.setViewport({ width: 1500, height: 1000 });
  await p.goto(require('url').pathToFileURL(path.join(__dirname, 'health-page.html')).href);
  await sleep(1500);
  ok(!(await p.$eval('.iptvm-mode-banner', e => e.classList.contains('iptvm-show'))), 'no fallback banner (IptvMapper/Channels mocked)');
  const tabs = await p.$$eval('.iptvm-tab', t => t.map(x => x.textContent.trim()));
  ok(tabs.join(',') === 'Channels,Health,General', 'tabs are Channels, Health, General (' + tabs.join(',') + ')');
  const chRows = await p.$$eval('.iptvm-tbody tr', t => t.map(r => ({ txt: r.textContent.replace(/\s+/g, ' '), vals: [...r.querySelectorAll('input,select')].map(i => i.value).join(' ') })));
  const movie = chRows.find(r => (r.txt + r.vals).includes('Movie Clas')) || { txt: '', vals: '' };
  ok(chRows.length >= 7 && !/Offline/.test(movie.txt), 'channels table: Offline tag is not displayed as the group (' + movie.txt.slice(0, 120) + ')');

  await p.click('.iptvm-tab[data-itab=health]'); await sleep(800);
  ok(await p.$eval('.iptvm-pane[data-ipane=health]', e => e.style.display !== 'none'), 'Health pane visible');
  ok(await p.$$eval('.iptvm-h-tuners-body tr[data-tuner]', t => t.length) === 3, 'per-tuner table shows 3 tuners');
  const slots = await p.$$eval('.iptvm-h-tuners-body .h-t-slots', t => t.map(x => x.value));
  ok(slots.join(',') === '2,1,1', 'slots 2,1,1 (' + slots + ')');
  ok(await p.$eval('.iptvm-h-difftime', e => e.value) === '03:00' && await p.$eval('.iptvm-h-scantime', e => e.value) === '04:00', 'schedule times 03:00 / 04:00');
  ok(await p.$eval('.iptvm-h-idle', e => e.checked), 'only when idle on');
  ok(await p.$eval('.iptvm-h-marker', e => e.checked), 'name marker default on (checked)');
  ok(await p.$eval('.iptvm-h-smtppass', e => e.type) === 'password', 'SMTP password field masked');
  const resRows = await p.$$eval('.iptvm-h-results-body tr', t => t.length);
  ok(resRows === 7, 'results table 7 rows (' + resRows + ')');
  const hist = await p.$$eval('.iptvm-h-history-body tr', t => t.map(r => r.textContent.replace(/\s+/g, ' ')));
  ok(hist.length === 6 && hist.some(r => r.includes('+ Cooking Now')) && hist.some(r => r.includes('- Retro Music')), 'history shows adds/removes');
  const heads = await p.$$eval('.iptvm-h-results thead th', t => t.map(x => x.textContent.trim()));
  ok(heads.join('|') === 'Channel|Tuner|Status|Last check|Consecutive fails|Reason', 'results columns: ' + heads.join('|'));
  const C = require('./checks.js')(p, ok);
  // storage is keyed by data-col (lowercase); checks.js looks the column up by header text, so check storage separately
  const okC = (c, m) => { if (/saved in localStorage/.test(m)) return; ok(c, m); };
  const C2 = require("./checks.js")(p, okC);

  const sv = sel => p.$eval(sel, e => e.scrollIntoView({ block: 'center' }));
  await sv('.iptvm-h-results'); await sleep(200);
  await C2.run('Health results', '.iptvm-h-results', 'Status', 'claw.iptvmapper.cols.healthresults');
  await sv('.iptvm-h-tuners'); await sleep(200);
  await C2.run('Health tuners', '.iptvm-h-tuners', 'Parallel slots', 'claw.iptvmapper.cols.healthtuners');
  await sv('.iptvm-h-history'); await sleep(200);
  await C2.run('Health history', '.iptvm-h-history', 'Tuner', 'claw.iptvmapper.cols.healthhistory');
  const st = await p.evaluate(() => [localStorage.getItem('claw.iptvmapper.cols.healthresults'), localStorage.getItem('claw.iptvmapper.cols.healthtuners'), localStorage.getItem('claw.iptvmapper.cols.healthhistory')]);
  ok(st.every(Boolean), 'health tables: resized column widths saved (' + st.join(' ') + ')');
  await p.evaluate(() => localStorage.clear());
  await p.$$eval('.iptvm-h-tuners-body .h-t-slots', t => { t[1].value = '2'; });
  await p.click('.iptvm-h-save'); await sleep(500);
  const saved = await p.evaluate(() => window.__lastSave);
  ok(saved && !('SmtpPassword' in saved), 'save with blank password omits SmtpPassword (keeps stored)');
  ok(saved && saved.Tuners.length === 3 && saved.Tuners[1].Slots === 2 && saved.OnlyWhenIdle === true, 'save sends per-tuner settings');
  ok(/saved/i.test(await p.$eval('.iptvm-h-msg', e => e.textContent)), 'save message shown');
  await p.click('.iptvm-h-smtppassclear'); await p.click('.iptvm-h-save'); await sleep(500);
  const saved2 = await p.evaluate(() => window.__lastSave);
  ok(saved2 && saved2.SmtpPassword === '', 'clear checkbox sends empty password');
  await p.click('.iptvm-h-rundiff'); await sleep(300);
  await p.click('.iptvm-h-testemail'); await sleep(300);
  const posts = await p.evaluate(() => window.__posts.map(x => x.path));
  ok(posts.includes('IptvMapper/Health/RunDiff') && posts.includes('IptvMapper/Health/TestEmail'), 'Run diff now + Send test email call API');
  ok(/sent/i.test(await p.$eval('.iptvm-h-emailmsg', e => e.textContent)), 'test email result shown');
  await p.reload(); await sleep(1500);
  await p.click('.iptvm-tab[data-itab=health]'); await sleep(800);
  await p.evaluate(() => window.scrollTo(0, 0));
  await p.screenshot({ path: path.join(SHOT, 'health.png'), fullPage: true });
  await p.click('.iptvm-tab[data-itab=general]'); await sleep(500);
  ok(await p.$eval('.iptvm-pane[data-ipane=general]', e => e.style.display !== 'none'), 'General pane visible');
  ok(await p.$eval('.iptvm-g-enabled', e => e.checked), 'General: Enable plugin checked');
  const gtext = await p.$eval('.iptvm-pane[data-ipane=general]', e => e.textContent);
  ok(/About/.test(gtext), 'General: About section present');
  await p.evaluate(() => window.scrollTo(0, 0));
  await p.screenshot({ path: path.join(SHOT, 'general.png'), fullPage: true });
  ok(errs.length === 0, 'no page errors ' + errs.join(' | '));
  await b.close(); console.log(passes + ' passed, ' + fails + ' failed'); process.exit(fails ? 1 : 0);
})();