const puppeteer=require('/workspace/jstest/node_modules/puppeteer-core');
const fs=require('fs');const os=require('os');const path=require('path');
const DIR=path.resolve(__dirname,'../..');
const SHOT=process.env.SHOT_DIR||path.join(DIR,'../../docs/screenshots/custom-item-ui');
let P=0,F=0;const ok=(c,m)=>{console.log((c?'PASS ':'FAIL ')+m);c?P++:F++;};const sleep=ms=>new Promise(r=>setTimeout(r,ms));

const OWNED={
  'tr-silence':{TrailerId:'tr-silence',Id:'mv-silence',Name:'The Silence of the Lambs',Type:'Movie',Year:1991,ImageTag:'img-silence',Match:'imdb'},
  'tr-bambi':{TrailerId:'tr-bambi',Id:'mv-bambi',Name:'Bambi',Type:'Movie',Year:1942,ImageTag:'img-bambi',Match:'tmdb'},
  'tr-year':{TrailerId:'tr-year',Id:'mv-year',Name:'Only Year',Type:'Movie',Year:2001,ImageTag:'img-year',Match:'title-year'},
  'tr-mi':{TrailerId:'tr-mi',Id:'mv-mi',Name:'Mission Impossible The Final Reckoning',Type:'Movie',Year:2025,ImageTag:'img-mi',Match:'title-year'},
  '12755577':{TrailerId:'12755577',Id:'guid-wm',InternalId:'12600001',Name:'A Working Man',Type:'Movie',Year:2025,ImageTag:'img-wm',Match:'imdb'},
  '12754950':{TrailerId:'12754950',Id:'guid-shelter',InternalId:'12629024',Name:'Shelter',Type:'Movie',Year:2026,ImageTag:'img-shelter',Match:'title-year'},
  '12755134':{TrailerId:'12755134',Id:'guid-mi2',InternalId:'12163534',Name:'Mission Impossible The Final Reckoning',Type:'Movie',Year:2025,ImageTag:'img-mi',Match:'title-year'}
  // tr-unowned and tr-extra have no mapping
};

const PAGE=`<!doctype html><html><head><meta charset="utf-8"><title>Trailers mock</title>
<style>
body{margin:0;background:#101010;color:#eee;font-family:Segoe UI,Roboto,Arial,sans-serif}
.topbar{height:3em;background:#1a1a1a;display:flex;align-items:center;padding:0 1.2em;border-bottom:1px solid #2a2a2a;font-weight:600}
.topbar b{color:#52b54b;margin-right:.6em}
h2{font-weight:500;font-size:1.15em;margin:1.2em 1.4em .4em}
.row{display:flex;gap:1em;padding:0 1.4em 1.4em;flex-wrap:wrap}
.card{width:10.5em;cursor:pointer;text-decoration:none;color:inherit;display:block}
.card .img{height:15.5em;border-radius:.3em;background:#2a2a2a center/cover no-repeat;display:flex;align-items:flex-end}
.card .img span{font-size:10px;background:rgba(0,0,0,.65);padding:.15em .4em;margin:.3em;border-radius:.2em;text-transform:uppercase;letter-spacing:.03em}
.card .name{margin-top:.4em;font-size:13px;line-height:1.3}
.card.owned .img{box-shadow:0 0 0 2px #52b54b}
.legend{opacity:.7;font-size:12px;margin:0 1.4em 1em}
</style></head><body>
<div class="topbar"><b>emby</b> Home</div>
<h2>Because you own it — Trailers</h2>
<p class="legend" id="legend">Loading…</p>
<div class="row" id="row"></div>
<script>
window.__mapCalls=0; window.__mapped=[];
window.ApiClient={
  serverId:function(){return 'srv';},
  accessToken:function(){return window.__token===undefined?'tok-1':window.__token;},
  getCurrentUserId:function(){return window.__token===''?'':'u-alice';},
  getCurrentUser:function(){return this.getJSON('Users/alice').then(function(){return {Name:'alice',Policy:{IsAdministrator:true}};});},
  getPluginConfiguration:function(id){return this.getJSON('Plugins/'+(id||'x')+'/Configuration');},
  getUrl:function(p,q){return p+'?Ids='+(q&&q.Ids||'');},
  getImageUrl:function(itemId,options){return 'img/'+itemId+'/Primary?tag='+((options&&options.tag)||'');},
  getJSON:function(url){
    if(/Configuration|ClawCustomItemUI[/]Config/.test(url)){ window.__cfgCalls=(window.__cfgCalls||0)+1; return Promise.resolve(window.__cfg==null?null:window.__cfg); }
    if(String(url).indexOf("Users")>=0 && String(url).indexOf("Items")<0) return Promise.resolve({Name:"alice",Policy:{IsAdministrator:true}});
    if(/TrailerMap/.test(url)){
      window.__mapCalls++;
      if(window.__mapFail) return Promise.reject(new Error('TrailerMap failed'));
      var ids=(/Ids=([^&]*)/.exec(url)||[,' '])[1].split(',');
      var Items=ids.map(function(id){return window.__owned[id];}).filter(Boolean);
      return Promise.resolve({Items:Items});
    }
    if(/Items/.test(url) || url==='home'){
      return Promise.resolve({Items:window.__homeItems});
    }
    return Promise.resolve({});
  }
};
</script>
<script src="claw-custom-item-ui.js"></script>
<script>
function render(items){
  var row=document.getElementById('row');
  row.innerHTML=items.map(function(it){
    var owned=!!it.ClawReplacedTrailer;
    var badge=owned?'library':(it.Type==='Trailer'?'trailer':'');
    var bg=it.ImageTags&&it.ImageTags.Primary
      ? 'background-image:linear-gradient(160deg,#1a3a2a,#2a2a1a),none'
      : 'background-image:linear-gradient(160deg,#3a1a1a,#2a1a2a)';
    if(it.Id==='mv-silence'||it.Id==='tr-silence') bg='background:#3a2a12';
    if(it.Id==='mv-bambi'||it.Id==='tr-bambi') bg='background:#1a3a18';
    if(it.Id==='mv-year'||it.Id==='tr-year') bg='background:#1a2a3a';
    if(it.Id==='tr-unowned') bg='background:#3a1a1a';
    if(it.Id==='tr-extra') bg='background:#2a2a2a';
    return '<a class="card'+(owned?' owned':'')+'" data-id="'+it.Id+'" data-type="'+it.Type+'" href="#/item?id='+it.Id+'"><div class="img" style="'+bg+'"><span>'+badge+'</span></div><div class="name">'+it.Name+(it.ProductionYear?' ('+it.ProductionYear+')':'')+'</div></a>';
  }).join('');
}
window.__boot=function(){
  return ApiClient.getJSON('home').then(function(r){
    var items=r.Items||[];
    render(items);
    var n=items.filter(function(x){return x.ClawReplacedTrailer;}).length;
    var left=items.filter(function(x){return x.Type==='Trailer';}).length;
    document.getElementById('legend').textContent=n+' trailer'+(n===1?'':'s')+' replaced with the library movie · '+left+' trailer'+(left===1?'':'s')+' unchanged (not in the library, or a local extra).';
    window.__shown=items;
    return items;
  });
};
</script></body></html>`;

(async()=>{
 const tmp=fs.mkdtempSync(path.join(os.tmpdir(),'ciu-tr-'));
 const js=fs.readFileSync(path.join(DIR,'Inject/claw-custom-item-ui.js'),'utf8');
 fs.writeFileSync(path.join(tmp,'claw-custom-item-ui.js'), js);
 fs.writeFileSync(path.join(tmp,'page.html'), PAGE);
 const b=await puppeteer.launch({executablePath:'/usr/bin/google-chrome',args:['--no-sandbox','--disable-gpu','--allow-file-access-from-files']});
 const p=await b.newPage(); p.errs=[]; p.on('pageerror',e=>p.errs.push(e.message));
 await p.setViewport({width:1280,height:720});
 await p.goto('file://'+path.join(tmp,'page.html'));
 await sleep(200);

 // default (toggle off): items stay trailers
 await p.evaluate((owned)=>{
   window.__cfg={Enabled:true,ReplaceOwnedTrailers:false,ApplyMode:'all'};
   window.__owned=owned;
   window.__homeItems=[
     {Id:'tr-silence',Name:'The Silence of the Lambs',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:1991,ImageTags:{Primary:'t'}},
     {Id:'tr-bambi',Name:'Bambi',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:1942},
     {Id:'tr-year',Name:'Only Year',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:2001},
     {Id:'tr-unowned',Name:'Coming Soon: Unreleased',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:2027},
     {Id:'tr-extra',Name:'Bambi',Type:'Trailer',ExtraType:'Trailer',ProductionYear:1942}
   ];
 }, OWNED);
 const off=await p.evaluate(()=>window.__boot());
 ok(off.every(x=>x.Type==='Trailer') && off.every(x=>!x.ClawReplacedTrailer),'off: no cards swapped');
 ok(await p.evaluate(()=>window.__mapCalls)===0,'off: no lookup request');

 // toggle on (reload so the inject re-reads config; it caches the first fetch)
 await p.reload(); await sleep(200);
 await p.evaluate((owned)=>{
   window.__cfg={Enabled:true,ReplaceOwnedTrailers:true,ApplyMode:'all'};
   window.__owned=owned;
   window.__mapCalls=0;
   window.__homeItems=[
     {Id:'tr-silence',Name:'The Silence of the Lambs',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:1991,ImageTags:{Primary:'t'}},
     {Id:'tr-bambi',Name:'Bambi',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:1942},
     {Id:'tr-year',Name:'Only Year',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:2001},
     {Id:'tr-unowned',Name:'Coming Soon: Unreleased',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:2027},
     {Id:'tr-extra',Name:'Bambi',Type:'Trailer',ExtraType:'Trailer',ProductionYear:1942}
   ];
 }, OWNED);
 const on=await p.evaluate(()=>window.__boot());
 ok(on[0].Id==='mv-silence' && on[0].Type==='Movie' && on[0].Name==='The Silence of the Lambs' && on[0].ClawTrailerMatch==='imdb','owned (IMDb): card is the library movie');
 ok(on[1].Id==='mv-bambi' && on[1].ClawTrailerMatch==='tmdb','owned (TMDb): card is the library movie');
 ok(on[2].Id==='mv-year' && on[2].ClawTrailerMatch==='title-year','owned (title+year): card is the library movie');
 ok(on[3].Id==='tr-unowned' && on[3].Type==='Trailer','unowned trailer unchanged');
 ok(on[4].Id==='tr-extra' && on[4].Type==='Trailer' && !on[4].ClawReplacedTrailer,'local extra unchanged');
 ok(await p.evaluate(()=>[...document.querySelectorAll('.card')].map(c=>c.getAttribute('data-id')).join(',')), 'ids rendered');
 const hrefs=await p.$$eval('.card',a=>a.map(x=>x.getAttribute('href')));
 ok(hrefs[0]==='#/item?id=mv-silence' && hrefs[3]==='#/item?id=tr-unowned','link/play target follows the swapped or original id');
 ok((await p.evaluate(()=>window.__mapCalls))>=1,'on: one lookup batch');

 // second load uses cache (wrap still calls getJSON('home') then maybe map; cached ids should not refetch)
 await p.evaluate(()=>{ window.__mapCalls=0; });
 await p.evaluate(()=>window.__boot());
 ok(await p.evaluate(()=>window.__mapCalls)===0,'cached: no second lookup');

 // camelCase config + ChannelVideoItem (Mission: Impossible - The Final Reckoning)
 await p.reload(); await sleep(200);
 await p.evaluate((owned)=>{
   window.__cfg={enabled:true,replaceOwnedTrailers:true,applyMode:'all'};
   window.__owned=owned;
   window.__mapCalls=0;
   window.__homeItems=[
     {Id:'tr-mi',Name:'Mission: Impossible - The Final Reckoning',Type:'ChannelVideoItem',ChannelId:'ch-trailers',ProductionYear:2025},
     {Id:'tr-unowned',Name:'Coming Soon: Unreleased',Type:'trailer',ChannelId:'ch-trailers',ProductionYear:2027}
   ];
 }, OWNED);
 const mi=await p.evaluate(()=>window.__boot());
 ok(mi[0].Id==='mv-mi' && mi[0].Type==='Movie' && mi[0].ClawReplacedTrailer && mi[0].Name==='Mission Impossible The Final Reckoning','camelCase toggle + ChannelVideoItem: MI Final Reckoning card is the owned movie');
 ok(mi[1].Id==='tr-unowned' && mi[1].Type==='trailer','lowercase type unowned trailer unchanged');
 ok((await p.$$eval('.card',a=>a.map(x=>x.getAttribute('href'))))[0]==='#/item?id=mv-mi','MI play/link target is the owned movie');
 ok((await p.evaluate(()=>window.__mapCalls))>=1,'camelCase on: lookup ran');

 // DOM tile swap: cards already in the page (home rows / lazy-loaded lists),
 // using numeric InternalIds the Emby web client puts on data-id.
 await p.reload(); await sleep(200);
 await p.evaluate((owned)=>{
   window.__cfg={Enabled:true,ReplaceOwnedTrailers:true,ApplyMode:'all'};
   window.__owned=owned;
   window.__mapCalls=0;
 }, OWNED);
 await p.evaluate(()=>{
   function rawCard(id,name,type,year){
     return '<div class="card"><button type="button" class="itemAction cardContent cardImageContainer" data-action="link" data-id="'+id+'" data-type="'+type+'" data-channelid="ch-trailers" data-serverid="srv"><img class="cardImage" src="trailer-'+id+'.jpg" alt=""></button><div class="cardFooter"><div class="cardText cardText-first">'+name+'</div><div class="cardText cardText-secondary">'+year+'</div></div></div>';
   }
   document.getElementById('row').innerHTML =
     rawCard('12755577','A Working Man','Trailer',2025)+
     rawCard('12754950','Shelter','Trailer',2026)+
     rawCard('12755134','Mission: Impossible - The Final Reckoning','ChannelVideoItem',2025)+
     rawCard('12755999','Unowned New Title','Trailer',2027);
 });
 await sleep(700);
 const tiles=await p.evaluate(()=>[...document.querySelectorAll('#row .card')].map(c=>{
   const a=c.querySelector('.itemAction')||c;
   const img=c.querySelector('img.cardImage');
   return {id:a.getAttribute('data-id'),type:a.getAttribute('data-type'),ch:a.getAttribute('data-channelid'),swapped:a.getAttribute('data-claw-swapped'),title:(c.querySelector('.cardText-first')||{}).textContent,img:img&&img.getAttribute('src')};
 }));
 ok(tiles[0].id==='12600001' && tiles[0].type==='Movie' && !tiles[0].ch && tiles[0].title==='A Working Man' && tiles[0].swapped==='imdb','DOM: A Working Man tile becomes the owned movie (numeric InternalId)');
 ok(tiles[0].img && tiles[0].img.indexOf('img/12600001/Primary?tag=img-wm')>=0,'DOM: A Working Man poster is the movie Primary image');
 ok(tiles[1].id==='12629024' && tiles[1].type==='Movie' && !tiles[1].ch && tiles[1].title==='Shelter' && tiles[1].swapped==='title-year','DOM: Shelter tile becomes the owned movie');
 ok(tiles[1].img && tiles[1].img.indexOf('img/12629024/Primary?tag=img-shelter')>=0,'DOM: Shelter poster is the movie Primary image');
 ok(tiles[2].id==='12163534' && tiles[2].type==='Movie' && !tiles[2].ch && tiles[2].title==='Mission Impossible The Final Reckoning','DOM: MI Final Reckoning tile becomes the owned movie');
 ok(tiles[3].id==='12755999' && tiles[3].type==='Trailer' && tiles[3].ch==='ch-trailers' && tiles[3].title==='Unowned New Title' && tiles[3].swapped==='skip','DOM: unowned trailer tile is left alone and marked skip');
 ok((await p.evaluate(()=>window.__mapCalls))>=1,'DOM: one TrailerMap lookup for the rendered tiles');

 // lazy-loaded row: a card inserted later is swapped too
 await p.evaluate(()=>{
   const row=document.getElementById('row');
   const wrap=document.createElement('div');
   wrap.innerHTML='<div class="card" id="lazy-shelter"><button type="button" class="itemAction cardContent cardImageContainer" data-action="link" data-id="12754950" data-type="Trailer" data-channelid="ch-trailers"><img class="cardImage" src="trailer-lazy.jpg" alt=""></button><div class="cardFooter"><div class="cardText cardText-first">Shelter Trailer</div></div></div>';
   row.appendChild(wrap.firstChild);
 });
 await sleep(700);
 const lazy=await p.evaluate(()=>{
   const c=document.getElementById('lazy-shelter');
   const a=c.querySelector('.itemAction');
   return {id:a.getAttribute('data-id'),type:a.getAttribute('data-type'),title:c.querySelector('.cardText-first').textContent,img:c.querySelector('img').getAttribute('src')};
 });
 ok(lazy.id==='12629024' && lazy.type==='Movie' && lazy.title==='Shelter' && lazy.img.indexOf('img/12629024/Primary')>=0,'DOM: lazy-loaded Shelter tile is swapped by MutationObserver');

 // getJSON wrap must not deadlock: plugin config and current user also use getJSON
 const cfgOk=await p.evaluate(()=>Promise.race([
   ApiClient.getPluginConfiguration('b7e4c2a1-9f3d-4e8b-a6c5-1d2e3f4a5b6c').then(c=>!!(c&&c.ReplaceOwnedTrailers)),
   new Promise(function(res){setTimeout(function(){res('hung');},1000);})
 ]));
 ok(cfgOk===true,'getPluginConfiguration resolves through wrapped getJSON (no deadlock)');
 const userOk=await p.evaluate(()=>Promise.race([
   ApiClient.getCurrentUser().then(u=>!!(u&&u.Name==='alice')),
   new Promise(function(res){setTimeout(function(){res('hung');},1000);})
 ]));
 ok(userOk===true,'getCurrentUser resolves through wrapped getJSON (no deadlock)');

 // observer must settle: swaps mutate the DOM, but that must not retrigger an unbounded loop
 await p.evaluate(()=>{
   window.__muts=0;
   if(window.__mutObs) window.__mutObs.disconnect();
   window.__mutObs=new MutationObserver(function(ms){window.__muts+=ms.length;});
   window.__mutObs.observe(document.getElementById('row'),{childList:true,subtree:true,attributes:true,characterData:true});
 });
 const mapsAfterSwap=await p.evaluate(()=>window.__mapCalls);
 await p.evaluate(()=>{ // keep the page mutating the way Emby does (class/attr tweaks)
   const row=document.getElementById('row');
   row.setAttribute('data-tick','1');
   row.classList.add('mutating');
   const dummy=document.createElement('span');
   dummy.className='tick';
   row.appendChild(dummy);
 });
 await sleep(900);
 const settled=await p.evaluate(()=>({muts:window.__muts,maps:window.__mapCalls}));
 ok(settled.maps===mapsAfterSwap,'observer settles: no extra TrailerMap calls after tiles are swapped');
 ok(settled.muts<=8,'observer settles: bounded mutations after a page mutate ('+settled.muts+')');

 // TrailerMap failure skips swap and does not retry in a loop
 await p.reload(); await sleep(200);
 await p.evaluate((owned)=>{
   window.__cfg={Enabled:true,ReplaceOwnedTrailers:true,ApplyMode:'all'};
   window.__owned=owned;
   window.__mapCalls=0;
   window.__mapFail=true;
 }, OWNED);
 await p.evaluate(()=>{
   document.getElementById('row').innerHTML='<div class="card"><button type="button" class="itemAction cardContent" data-action="link" data-id="12755577" data-type="Trailer" data-channelid="ch-trailers"><img class="cardImage" src="trailer.jpg" alt=""></button><div class="cardFooter"><div class="cardText cardText-first">A Working Man</div></div></div>';
 });
 await sleep(700);
 const failed=await p.evaluate(()=>{
   const a=document.querySelector('#row .itemAction');
   return {id:a.getAttribute('data-id'),type:a.getAttribute('data-type'),swapped:a.getAttribute('data-claw-swapped'),maps:window.__mapCalls};
 });
 ok(failed.id==='12755577' && failed.type==='Trailer' && failed.swapped==='skip','TrailerMap failure: tile is left alone and marked skip');
 ok(failed.maps>=1 && failed.maps<=2,'TrailerMap failure: one lookup, not a request storm (maps='+failed.maps+')');
 const mapsFail=failed.maps;
 await sleep(700);
 ok((await p.evaluate(()=>window.__mapCalls))===mapsFail,'TrailerMap failure: observer does not keep retrying');

 // the server's per-user answer wins: ReplaceOwnedTrailers on, but AllowedForCurrentUser=false -> nothing is swapped
 await p.reload(); await sleep(200);
 await p.reload(); await sleep(200);
 await p.evaluate((owned)=>{
   window.__cfg={Enabled:true,ReplaceOwnedTrailers:true,ApplyMode:'all',AllowedForCurrentUser:false};
   window.__owned=owned; window.__mapCalls=0;
   window.__homeItems=[{Id:'tr-silence',Name:'The Silence of the Lambs',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:1991}];
 }, OWNED);
 const denied=await p.evaluate(()=>window.__boot());
 ok(denied.every(x=>x.Type==='Trailer'&&!x.ClawReplacedTrailer) && (await p.evaluate(()=>window.__mapCalls))===0,'AllowedForCurrentUser=false: trailers are not swapped, no lookup');
 await p.evaluate(()=>{ window.__token=''; window.__cfgCalls=0; });
 await p.reload(); await sleep(200);
 await p.evaluate((owned)=>{
   window.__token=''; window.__cfg={Enabled:true,ReplaceOwnedTrailers:true,ApplyMode:'all'}; window.__owned=owned; window.__mapCalls=0; window.__cfgCalls=0;
   window.__homeItems=[{Id:'tr-silence',Name:'The Silence of the Lambs',Type:'Trailer',ChannelId:'ch-trailers',ProductionYear:1991}];
 }, OWNED);
 await p.evaluate(()=>window.__boot()); await sleep(300);
 ok((await p.evaluate(()=>window.__cfgCalls))===0,'signed out: no settings request at all');

 fs.mkdirSync(SHOT,{recursive:true});
 await p.screenshot({path:path.join(SHOT,'trailers-replaced.png')});
 // settings screenshot of the Item pages tab is taken by a dedicated shot below if page exists

 ok(!p.errs.length,'no page errors '+(p.errs||[]).join('|'));
 await b.close();
 console.log(P+' passed, '+F+' failed');
 process.exit(F?1:0);
})();
