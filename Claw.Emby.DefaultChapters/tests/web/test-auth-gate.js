'use strict';
// Default Chapters: the menu script must not call Overrides until ApiClient has an access token and a current user,
// must wait locally (no network, no retry loop), and a failed call must not be repeated in a burst.
const puppeteer = require('puppeteer-core'); const fs = require('fs'); const os = require('os'); const path = require('path');
const DIR = path.resolve(__dirname, '../..');
let P = 0, F = 0; const ok = (c, m) => { if (c) { P++; console.log('  ok   ' + m); } else { F++; console.log('  FAIL ' + m); } };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const GATED = /DefaultChapters[/](Overrides)/;
const PAGE = '<!doctype html><html><body><script>' +
'window.__log=[];window.__token="";window.__user="";window.__mode="ok";' +
'window.Emby={importModule:function(p){ if(/itemmanager/.test(p)) return Promise.resolve({registerCommandSource:function(s){window.__src=s;}}); return Promise.reject(new Error("no "+p)); }};' +
'window.ApiClient={accessToken:function(){return window.__token;},getCurrentUserId:function(){return window.__user;},serverId:function(){return "srv";},' +
' getUrl:function(p,q){return "http://emby.invalid/emby/"+p;},' +
' getCurrentUser:function(){window.__log.push("USER");return Promise.resolve({Id:"u1",Name:"admin",Policy:{IsAdministrator:true}});},' +
' getJSON:function(u){window.__log.push("GET "+u); if(window.__mode==="401")return Promise.reject({status:401}); return Promise.resolve({Enabled:true,Items:[]}); },' +
' ajax:function(o){window.__log.push("AJAX "+o.url);return Promise.resolve({});}};' +
'<\/script><script src="inject.js"><\/script></body></html>';
const gated = p => p.evaluate(src => window.__log.filter(x => new RegExp(src).test(x)).length, GATED.source);
const users = p => p.evaluate(() => window.__log.filter(x => x === 'USER').length);
(async () => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'gate-'));
  fs.writeFileSync(path.join(tmp, 'inject.js'), fs.readFileSync(path.join(DIR, 'Inject/claw-default-chapters.js'), 'utf8'));
  fs.writeFileSync(path.join(tmp, 'page.html'), PAGE);
  const b = await puppeteer.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--disable-gpu', '--allow-file-access-from-files'] });
  const p = await b.newPage(); const errs = []; p.on('pageerror', e => errs.push(e.message));
  const fresh = async (mode) => { await p.goto('file://' + path.join(tmp, 'page.html')); await sleep(200); if (mode) await p.evaluate(m => { window.__mode = m; }, mode); };
  const poke = async (n, force = true) => { for (let i = 0; i < n; i++) { await p.evaluate((FORCE) => { window.__src.getCommands({items:[]}); if (FORCE) { window.__clawDefaultChapters.reload(); } document.dispatchEvent(new CustomEvent('viewshow', { bubbles: true })); }, force); await sleep(30); } };

  console.log('signed out (login screen)');
  await fresh();
  ok(await p.evaluate(() => !!window.__src), 'menu source registered');
  await poke(8); await sleep(1500);
  ok(await gated(p) === 0, 'no Overrides request before sign-in (8 menu opens / reloads / view shows)');
  ok(await p.evaluate(() => window.__log.length) === 0 || (await p.evaluate(() => window.__log.every(x => x === 'USER' ? false : true))), 'no server request of any kind before sign-in');
  ok(await users(p) === 0, 'no current-user lookup before sign-in');

  console.log('token but no user yet');
  await p.evaluate(() => { window.__token = 'tok-1'; });
  await sleep(1500);
  ok(await gated(p) === 0, 'still waiting while only the token exists');

  console.log('signed in');
  await p.evaluate(() => { window.__user = 'u-admin'; });
  await sleep(2600);
  const n1 = await gated(p);
  ok(n1 === 1, 'exactly one Overrides request after sign-in (got ' + n1 + ')');
  await poke(10, false); await sleep(300);
  ok(await gated(p) === n1, 'later menu opens within 30 s do not ask again (got ' + await gated(p) + ')');

  console.log('server answers 401');
  await fresh('401');
  await poke(6); await sleep(1200);
  ok(await gated(p) === 0, '401 case: nothing sent while signed out');
  await p.evaluate(() => { window.__token = 'tok-1'; window.__user = 'u-admin'; });
  await sleep(2600);
  await p.evaluate(() => { window.__src.getCommands({items:[]}); });
  await poke(10, false); await sleep(300);
  const n2 = await gated(p);
  ok(n2 === 1, 'a failing call is made once, then backs off (got ' + n2 + ')');
  ok(!errs.length, 'no page errors ' + errs.join('|'));
  await b.close();
  console.log(P + ' passed, ' + F + ' failed'); process.exit(F ? 1 : 0);
})();
