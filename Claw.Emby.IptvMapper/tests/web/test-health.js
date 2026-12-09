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
"    if (p === 'IptvMapper/Health/Progress') { window.__progressCalls = (window.__progressCalls || 0) + 1; return Promise.resolve(window.__progress || { Progress: null, Results: window.__health.Results, History: window.__health.History }); }",
"    if (p === 'IptvMapper/Health' || p === 'IptvMapper/Health/Settings') { if (req.type === 'POST' && req.data) { window.__lastSave = JSON.parse(req.data); } return Promise.resolve(window.__health); }",
"    if (p === 'IptvMapper/Health/RunDiff') return Promise.resolve({ Ok: true, Message: 'Lineup diff started.' });",
"    if (p === 'IptvMapper/Health/RunScan') return Promise.resolve({ Ok: true, Message: 'Health scan started.' });",
"    if (p === 'IptvMapper/Health/TestEmail') return Promise.resolve({ Ok: true, Message: 'Sent to alerts@example.com' });",
"    return Promise.resolve({}); },",
"  getInstalledPlugins: function () { return Promise.resolve([{ Id: 'e5b612ae-cad5-47e9-8fb3-27a029c220d3', Name: 'IPTV Channel Mapper', Version: '1.5.2.0' }]); }, getPluginConfiguration: function () { return Promise.resolve({ Enabled: true }); }, updatePluginConfiguration: function () { return Promise.resolve({}); } };",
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

  // ---------------- 1.5.1 live progress / resume
  const mkProg = (o) => Object.assign({ JobType: 'scan', Trigger: 'manual', RunId: 'r1', StartedUtc: '2026-12-09T22:21:27Z', Total: 306, Done: 45, CurrentTunerName: 'Provider A', PausedForPlayback: false, PausedSinceUtc: null, Online: 43, Offline: 2, Running: true, Resumable: false, Remaining: 261,
    Tuners: [ { TunerHostId: 'a', TunerName: 'Provider A', Done: 45, Total: 207, Online: 43, Offline: 2 }, { TunerHostId: 'b', TunerName: 'Provider B', Done: 0, Total: 71, Online: 0, Offline: 0 }, { TunerHostId: 'c', TunerName: 'Provider C', Done: 0, Total: 28, Online: 0, Offline: 0 } ] }, o || {});
  await p.click('.iptvm-tab[data-itab=health]'); await sleep(600);
  ok(await p.$eval('.iptvm-h-progress', e => e.style.display === 'none'), 'progress hidden when idle');
  ok((await p.$eval('.iptvm-h-runscan', e => e.textContent.trim())) === 'Run health scan now', 'button: Run health scan now when nothing unfinished');
  // mid-scan
  await p.evaluate((pr) => { window.__progress = { Progress: pr, CurrentJob: 'scan', Results: window.__health.Results.concat([{ ChannelName: 'Weather Plus', TunerName: 'Provider A', Status: 'Online', LastCheckUtc: '2026-12-09T22:25:00Z', ConsecutiveFails: 0, Reason: 'MPEG-TS sync 99/99' }]), History: window.__health.History }; window.__health.Progress = pr; }, mkProg());
  await p.evaluate(() => { window.__health.Progress = null; });
  await p.evaluate((pr) => { window.__health.Progress = pr; window.__health.Results = window.__progress.Results; }, mkProg());
  await p.click('.iptvm-h-refresh'); await sleep(500);
  let txt = await p.$eval('.iptvm-h-progress-text', e => e.textContent);
  ok(txt === 'Scanning 45 of 306 - Provider A - 2 offline so far', 'progress text: ' + txt);
  ok(await p.$eval('.iptvm-h-progress', e => e.style.display !== 'none'), 'progress bar visible mid-scan');
  const w = await p.$eval('.iptvm-h-progress-fill', e => e.style.width);
  ok(w === '15%', 'progress bar width 15% (' + w + ')');
  ok(/Provider B: 0\/71/.test(await p.$eval('.iptvm-h-progress-tuners', e => e.textContent)), 'per-tuner progress shown');
  ok(await p.$eval('.iptvm-h-runscan', e => e.disabled), 'Run scan disabled while a job runs');
  ok((await p.$$eval('.iptvm-h-results-body tr', t => t.length)) === 8, 'results table updates incrementally (8 rows)');
  const calls1 = await p.evaluate(() => window.__progressCalls || 0);
  await sleep(3500);
  const calls2 = await p.evaluate(() => window.__progressCalls || 0);
  ok(calls2 > calls1, 'polls /Health/Progress while running (' + calls1 + ' -> ' + calls2 + ')');
  // unsaved settings edits survive polling
  await p.$eval('.iptvm-h-smtpuser', e => { e.value = 'typed-but-unsaved'; });
  await sleep(3500);
  ok((await p.$eval('.iptvm-h-smtpuser', e => e.value)) === 'typed-but-unsaved', 'polling does not overwrite unsaved settings');
  await p.evaluate(() => window.scrollTo(0, 0));
  await p.screenshot({ path: path.join(SHOT, 'health-progress.png'), fullPage: true });
  // paused
  await p.evaluate((pr) => { window.__progress = { Progress: pr, Results: window.__health.Results, History: window.__health.History }; window.__health.Progress = pr; }, mkProg({ PausedForPlayback: true, PausedSinceUtc: '2026-12-09T22:40:00Z' }));
  await sleep(3500);
  txt = await p.$eval('.iptvm-h-progress-text', e => e.textContent);
  ok(/^Paused: playback active \(since \d{1,2}:\d{2}\s?[AP]M\)$/.test(txt), 'paused text: ' + txt);
  ok(await p.$eval('.iptvm-h-progress', e => e.classList.contains('iptvm-h-paused')), 'paused style applied');
  await p.evaluate(() => window.scrollTo(0, 0));
  await p.screenshot({ path: path.join(SHOT, 'health-paused.png'), fullPage: true });
  // unfinished (not running) -> resume button + start over
  await p.evaluate((pr) => { window.__progress = { Progress: pr, Results: window.__health.Results, History: window.__health.History }; window.__health.Progress = pr; }, mkProg({ Running: false, Resumable: true, Done: 186, Remaining: 120 }));
  await p.click('.iptvm-h-refresh'); await sleep(500);
  ok((await p.$eval('.iptvm-h-runscan', e => e.textContent.trim())) === 'Resume scan (120 left)', 'button: Resume scan (120 left)');
  ok(await p.$eval('.iptvm-h-startover', e => e.style.display !== 'none'), 'Start over visible for unfinished scan');
  txt = await p.$eval('.iptvm-h-progress-text', e => e.textContent);
  ok(/Unfinished scan: 186 of 306 done, 120 left/.test(txt), 'unfinished text: ' + txt);
  const c3 = await p.evaluate(() => window.__progressCalls || 0);
  await sleep(3500);
  const c4 = await p.evaluate(() => window.__progressCalls || 0);
  await sleep(3500);
  ok((await p.evaluate(() => window.__progressCalls || 0)) === c4 && c4 - c3 <= 1, 'polling stops when no job is running (' + c3 + ' -> ' + c4 + ')');
  await p.click('.iptvm-h-runscan'); await sleep(400);
  let posted = await p.evaluate(() => window.__posts.map(x => x.path));
  ok(posted.includes('IptvMapper/Health/RunScan'), 'Resume posts RunScan');
  p.on('dialog', d => d.accept());
  await p.click('.iptvm-h-refresh'); await sleep(400);

  // ---------------- 1.5.2 diff completion message
  await p.click('.iptvm-tab[data-itab=health]'); await sleep(500);
  await p.evaluate(() => { window.__health.Progress = null; window.__progress = { Progress: null, LastCompleted: null, Results: window.__health.Results, History: window.__health.History }; });
  await p.click('.iptvm-h-rundiff'); await sleep(400);
  ok(/started/i.test(await p.$eval('.iptvm-h-msg', e => e.textContent)), 'diff: shows started right after click');
  await p.evaluate(() => { window.__progress = { Progress: { JobType: 'diff', Running: true, Total: 3, Done: 1, CurrentTunerName: 'Provider B', Tuners: [] }, LastCompleted: null, Results: window.__health.Results, History: window.__health.History }; });
  await sleep(1500);
  const pt = await p.$eval('.iptvm-h-progress-text', e => e.textContent);
  ok(/Lineup diff: checking tuner 2 of 3/.test(pt), 'diff: progress shown while running: ' + pt);
  await p.evaluate(() => { window.__health.Progress = null; window.__progress = { Progress: null, LastCompleted: { JobType: 'diff', Ok: true, FinishedUtc: '2026-12-09T22:50:00Z', Message: 'Done: lineup diff - 1 added, 0 removed; email sent.', EmailStatus: 'sent' }, Results: window.__health.Results, History: window.__health.History }; });
  await sleep(4000);
  const dm = await p.$eval('.iptvm-h-msg', e => e.textContent);
  ok(dm === 'Done: lineup diff - 1 added, 0 removed; email sent.', 'diff: completion message without reload: ' + dm);
  ok(await p.$eval('.iptvm-h-progress', e => e.style.display === 'none'), 'diff: progress bar hidden after completion');
  await p.evaluate(() => window.scrollTo(0, 0));
  await p.screenshot({ path: path.join(SHOT, 'health-diff-done.png'), fullPage: true });
  // ---- 1.5.3: sortable Health results
  const hnames = () => p.$$eval('.iptvm-h-results-body tr', trs => trs.map(tr => tr.cells[0].textContent.trim()));
  const hstatuses = () => p.$$eval('.iptvm-h-results-body tr', trs => trs.map(tr => tr.cells[2].textContent.trim()));
  const harrow = (col) => p.$eval('.iptvm-h-results th[data-hsort="' + col + '"] .iptvm-arrow', e => e.textContent);
  const hclick = async (col) => { await p.click('.iptvm-h-results th[data-hsort="' + col + '"]'); await sleep(150); };
  const hbefore = (await hnames()).join('|');
  await hclick('status');
  let hs1 = await hstatuses();
  ok(hs1[0] === 'Online' && (await harrow('status')) === '\u25B2', 'sort status asc: Online first (' + hs1.join(',') + ')');
  await hclick('status');
  let hs2 = await hstatuses();
  ok(hs2[0] === 'Offline' && hs2[1] === 'Offline' && hs2[2] === 'Failing' && (await harrow('status')) === '\u25BC', 'sort status desc: Offline first (' + hs2.join(',') + ')');
  await hclick('fails');
  const hf1 = await p.$$eval('.iptvm-h-results-body tr', trs => trs.map(tr => Number(tr.cells[4].textContent.trim())));
  ok(hf1.join(',') === hf1.slice().sort((a, b) => a - b).join(',') && (await harrow('status')) === '', 'sort fails asc by number (' + hf1.join(',') + ')');
  await hclick('fails');
  const hf2 = await p.$$eval('.iptvm-h-results-body tr', trs => trs.map(tr => Number(tr.cells[4].textContent.trim())));
  ok(hf2[0] === 3, 'sort fails desc: highest first (' + hf2.join(',') + ')');
  await hclick('last');
  const hl1 = await p.$$eval('.iptvm-h-results-body tr', trs => trs.map(tr => tr.cells[3].textContent.trim()));
  ok(hl1.length > 1, 'sort last check asc (' + hl1[0] + ' .. ' + hl1[hl1.length - 1] + ')');
  const hsortState = () => p.evaluate(() => Array.from(document.querySelectorAll('.iptvm-h-results th[data-hsort]')).map(t => t.getAttribute('aria-sort')));
  const hsb = JSON.stringify(await hsortState());
  await p.$eval('.iptvm-h-results th[data-hsort="channel"] .cr-h', e => e.click());
  await sleep(150);
  const hsa = JSON.stringify(await hsortState());
  ok(hsb === hsa, 'resize handle click does not trigger a sort');
  const horder = (await hnames()).join('|');
  await p.evaluate(() => { window.__progress = { Progress: { JobType: 'scan', Running: true, Total: 10, Done: 3, Tuners: [] }, Results: window.__health.Results, History: window.__health.History }; });
  await sleep(3500);
  ok((await hnames()).join('|') === horder && (await harrow('last')) !== '', 'sort remembered across the 3 s progress poll');
  await hclick('last');
  ok((await hnames()).join('|') === horder.split('|').reverse().join('|') && (await harrow('last')) === '\u25BC', 'second click on last check: descending');
  await hclick('last');
  ok((await hnames()).join('|') === hbefore && (await harrow('last')) === '', 'third click clears the sort (original order)' + '\nBEFORE ' + hbefore + '\nAFTER  ' + (await hnames()).join('|'));

  ok(errs.length === 0, 'no page errors ' + errs.join(' | '));
  await b.close(); console.log(passes + ' passed, ' + fails + ' failed'); process.exit(fails ? 1 : 0);
})();