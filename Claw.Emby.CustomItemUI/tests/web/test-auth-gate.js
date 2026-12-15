'use strict';
// Custom Item UI: the injected script must not touch the server before sign-in, must use the non-admin
// ClawCustomItemUI/Config route (never Plugins/{id}/Configuration), and must not retry in a burst after a failure.
const puppeteer = require('puppeteer-core'); const fs = require('fs'); const os = require('os'); const path = require('path');
const DIR = path.resolve(__dirname, '../..');
let P = 0, F = 0; const ok = (c, m) => { if (c) { P++; console.log('  ok   ' + m); } else { F++; console.log('  FAIL ' + m); } };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const PAGE = '<!doctype html><html><body><div id="v"><div class="dashboardSections"></div></div><script>' +
'window.__log=[];window.__token="";window.__user="";window.__mode="ok";' +
'window.ApiClient={accessToken:function(){return window.__token;},getCurrentUserId:function(){return window.__user;},' +
' getUrl:function(p){return "http://emby.invalid/emby/"+p;}, serverId:function(){return "srv";},' +
' getCurrentUser:function(){return Promise.resolve({Id:window.__user||"u",Name:"Alice",Policy:{IsAdministrator:false}});},' +
' getPluginConfiguration:function(id){window.__log.push("PLUGINCFG "+id);return Promise.reject({status:403});},' +
' getJSON:function(u){window.__log.push("GET "+u);' +
'   if(/ClawCustomItemUI[/]Config/.test(u)){ if(window.__mode==="403")return Promise.reject({status:403}); if(window.__mode==="500")return Promise.reject({status:500});' +
'     return Promise.resolve({Enabled:true,ApplyMode:"all",EnableDashboardLayout:false,AllowedForCurrentUser:true}); }' +
'   return Promise.resolve({}); }};' +
'<\/script><script src="claw-custom-item-ui.js"><\/script></body></html>';
const cfgCalls = p => p.evaluate(() => window.__log.filter(x => /ClawCustomItemUI[/]Config/.test(x)).length);
const adminCalls = p => p.evaluate(() => window.__log.filter(x => /PLUGINCFG|Plugins[/].*Configuration/.test(x)).length);
const views = async (p, n) => { for (let i = 0; i < n; i++) { await p.evaluate(() => document.getElementById('v').dispatchEvent(new CustomEvent('viewshow', { bubbles: true }))); await sleep(40); } };
(async () => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'ciu-gate-'));
  fs.writeFileSync(path.join(tmp, 'claw-custom-item-ui.js'), fs.readFileSync(path.join(DIR, 'Inject/claw-custom-item-ui.js'), 'utf8'));
  fs.writeFileSync(path.join(tmp, 'page.html'), PAGE);
  const b = await puppeteer.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--disable-gpu', '--allow-file-access-from-files'] });
  const p = await b.newPage(); const errs = []; p.on('pageerror', e => errs.push(e.message));
  const fresh = async (mode) => { await p.goto('file://' + path.join(tmp, 'page.html')); await sleep(150); if (mode) await p.evaluate(m => { window.__mode = m; }, mode); };

  console.log('signed out');
  await fresh();
  await views(p, 10); await p.evaluate(() => window.__clawItem.process(document.body)); await p.evaluate(() => window.__clawDash.refresh(document.getElementById('v'))); await sleep(1500);
  ok(await cfgCalls(p) === 0, 'no settings request while signed out (10 view shows, item process, dashboard refresh)');
  ok(await adminCalls(p) === 0, 'never calls the admin Plugins/{id}/Configuration route');
  ok(await p.evaluate(() => window.__log.length) === 0, 'no request of any kind from the script while signed out');

  console.log('sign-in');
  await p.evaluate(() => { window.__token = 'tok-1'; window.__user = 'u-alice'; });
  await sleep(2600);
  const afterIn = await cfgCalls(p); ok(afterIn >= 1 && afterIn <= 2, 'one or two settings requests after sign-in, all on the non-admin route (got ' + afterIn + ')');
  ok(await adminCalls(p) === 0, 'still no admin-route call');
  await views(p, 10); await sleep(300);
  ok(await cfgCalls(p) <= afterIn + 10, 'later re-reads are at most one per page show (got ' + await cfgCalls(p) + ')');

  console.log('403 from the server (denied)');
  await fresh('403');
  await p.evaluate(() => { window.__token = 'tok-1'; window.__user = 'u-alice'; });
  await views(p, 15); await sleep(2600); await views(p, 15);
  ok(await cfgCalls(p) === 1, 'denied: one request, then defaults with no retry (got ' + await cfgCalls(p) + ')');
  await p.evaluate(() => { window.__token = 'tok-2'; });
  await views(p, 15); await sleep(300);
  ok(await cfgCalls(p) === 2, 'denied: a new sign-in (new token) tries once more (got ' + await cfgCalls(p) + ')');
  await views(p, 15); await sleep(300);
  ok(await cfgCalls(p) === 2, 'denied again: still no retry loop');

  console.log('500 from the server (outage)');
  await fresh('500');
  await p.evaluate(() => { window.__token = 'tok-1'; window.__user = 'u-alice'; });
  await views(p, 20); await sleep(2600); await views(p, 20);
  ok(await cfgCalls(p) === 1, 'server error: one request, 5-minute back-off (got ' + await cfgCalls(p) + ')');
  ok(await adminCalls(p) === 0, 'server error: no fallback to the admin route');
  ok(!errs.length, 'no page errors ' + errs.join('|'));
  await b.close();
  console.log(P + ' passed, ' + F + ' failed'); process.exit(F ? 1 : 0);
})();
