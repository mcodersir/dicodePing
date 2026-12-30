const assert=require('node:assert/strict');const fs=require('fs');const path=require('path');const http=require('http');const {chromium}=require('playwright');
(async()=>{const root=path.resolve('web');const server=http.createServer((req,res)=>{const file=path.join(root,(req.url==='/'?'index.html':req.url).split('?')[0]);try{const data=fs.readFileSync(file);res.setHeader('Content-Type',file.endsWith('.css')?'text/css':file.endsWith('.js')?'application/javascript':file.endsWith('.svg')?'image/svg+xml':file.endsWith('.html')?'text/html':'application/octet-stream');res.end(data)}catch{res.writeHead(404);res.end()}});await new Promise(r=>server.listen(0,'127.0.0.1',r));const base='http://127.0.0.1:'+server.address().port;const browser=await chromium.launch({executablePath:process.env.CHROMIUM_EXECUTABLE,headless:true,args:['--no-sandbox']});try{for(const width of [1440,820,390,320]){const page=await browser.newPage({viewport:{width,height:950}});let errors=[];page.on('pageerror',e=>errors.push(String(e)));await page.route('https://api.github.com/**',r=>r.abort());await page.goto(base);const support=page.locator('header a[href="https://daramet.com/dicode"]');const telegram=page.locator('header a[href="https://t.me/dicodeping"] svg');const packageNote=page.locator('[data-i18n="androidPackageNote"]');if(await support.innerText()!=='حمایت'||!(await telegram.isVisible())||!(await packageNote.innerText()).includes('نسخهٔ پشتیبان'))throw Error('Missing header links or Persian Android package guidance');const downloadLinks=await page.locator('.asset').evaluateAll(nodes=>nodes.map(n=>({href:n.href,asset:n.dataset.asset})));if(downloadLinks.length!==36||new Set(downloadLinks.map(x=>x.asset)).size!==36||downloadLinks.some(x=>!x.href.includes('/v5.1.97/DicodePing-5.1.97-')))throw Error('Release download assets are incomplete or stale');
const tabs=page.locator('[role=tablist] [role=tab]');
assert.deepEqual(await tabs.evaluateAll(els=>els.map(el=>el.id)),['desktop-tab','android-tab','cli-tab']);
const expectedOptimized=['windows-x64-installer.exe','windows-x86-installer.exe','linux-x64.deb','macos-arm64.dmg','macos-x64.dmg'];
const assets=await page.locator('[data-asset]').evaluateAll(els=>els.map(el=>el.dataset.asset));
assert.equal(assets.length,36);assert.equal(new Set(assets).size,36);
for(const language of ['fa','en']){
 if(language==='en')await page.locator('#language').click();
 assert.equal(await page.locator('html').getAttribute('dir'),language==='fa'?'rtl':'ltr');
 await page.locator('#desktop-tab').click();
 assert.deepEqual((await page.locator('#desktop-panel .primary[data-asset]').evaluateAll(els=>els.map(el=>el.dataset.asset))).sort(),expectedOptimized.sort());
 assert.equal(await page.locator('[role=tabpanel]:visible').count(),1);
 assert.deepEqual(await page.locator('#desktop-panel .download-family h3').allTextContents(),['Windows','macOS','Linux']);
 assert.equal(await page.locator('#desktop-panel .download-edition').count(),5);
 for(const options of await page.locator('#desktop-panel .download-options').all()){
  assert.equal(await options.evaluate(el=>el.open),false);
  await options.locator('summary').click();
  assert.ok(await options.locator('[data-asset]:visible').count()>=2);
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false,'Expanded downloads overflow at '+width);
  await options.locator('summary').click();
 }
 assert.equal(await page.locator('header .fox-guide-link').getAttribute('href'),language==='fa'?'fox.html':'fox.html#english');

 assert.equal(await page.locator('#windows-legacy a[data-asset]').count(),2);
 for(const arch of ['x86','x64']) assert.equal(await page.locator('#windows-legacy a[data-asset="windows-legacy-'+arch+'-portable.zip"]').isVisible(),true);
 assert.match(await page.locator('#windows-legacy').innerText(),/Windows 7 SP1.*\.NET Framework 4\.8/s);
 assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false,'Desktop overflow at '+width);
 // Linux and Windows use different system-ui fallback metrics. Exercise a
 // wider badge font independently from the real unmodified viewport check.
 if(width===320){
  const stressStyle=await page.addStyleTag({content:'#windows-legacy .arch { font-size: 15px; }'});
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false,'Desktop overflow with wider Legacy badge font');
  const badge=await page.locator('#windows-legacy .arch').evaluate(el=>({scroll:el.scrollWidth,client:el.clientWidth,within:el.getBoundingClientRect().width<=el.parentElement.getBoundingClientRect().width}));
  assert.equal(badge.within,true,'Legacy badge extends outside its container');
  assert.ok(badge.scroll<=badge.client,'Legacy badge text is clipped or overflowing');
  await stressStyle.evaluate(el=>el.remove());
 }
 await page.locator('#desktop-tab').focus();
 await page.keyboard.press(language==='fa'?'ArrowLeft':'ArrowRight');
 assert.equal(await page.locator('#android-tab').getAttribute('aria-selected'),'true');
 assert.equal(await page.locator('#android-tab').evaluate(el=>el===document.activeElement),true);
 assert.equal(await page.locator('#android-panel .primary[data-asset="arm64-v8a.apk"]').isVisible(),true);
 assert.equal(await page.locator('#android-panel a[data-asset="universal.apk"]').isVisible(),true);
 assert.equal(await page.locator('#android9').isVisible(),true);
 assert.equal(await page.locator('#android9 a').count(),2);
 assert.equal(await page.locator('#android9 a[data-asset="android9-optimized-arm64-v8a.apk"]').isVisible(),true);
 assert.equal(await page.locator('#android9 a[data-asset="android9-optimized-armeabi-v7a.apk"]').isVisible(),true);
 assert.equal(await page.locator('[data-asset="android-optimized-universal.apk"]').count(),0);
 const help=page.locator('#android-panel .android-install-help');
 await help.evaluate(el=>{el.open=true});
 assert.match(await help.innerText(),language==='fa'?/حذف نکن/:/do not uninstall/i);
 assert.match(await help.innerText(),/arm64-v8a\.apk.*universal\.apk.*-tv-/s);
 assert.match(await page.locator('#android-panel .package-note').innerText(),language==='fa'?/نسخهٔ پشتیبان/:/back up/i);
 assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false,'Android overflow at '+width);
 await page.locator('#android-tab').focus();await page.keyboard.press('End');
 assert.equal(await page.locator('#cli-tab').getAttribute('aria-selected'),'true');
 assert.equal(await page.locator('#cli-panel [data-asset$="-cli.zip"]:visible').count(),5);
 await page.keyboard.press('Home');
 assert.equal(await page.locator('#desktop-tab').getAttribute('aria-selected'),'true');
 assert.equal(await page.locator('#routers').isVisible(),true);
 assert.equal(await page.locator('#routers').evaluate(e=>e.closest('[role=tabpanel]')===null),true);
 assert.equal(await page.locator('#routers [data-asset]').count(),2);
}
await page.locator('#theme').click();let overflow=await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth);if(overflow)throw Error('Horizontal overflow at '+width);await page.screenshot({path:'web-qa-'+width+'.png',fullPage:true});if(await page.locator('html').getAttribute('lang')!=='en')throw Error('Language failed');if(await support.innerText()!=='Support'||!(await packageNote.innerText()).includes('back up'))throw Error('English download guidance missing');if(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth))throw Error('English overflow at '+width);if(errors.length)throw Error(errors.join('\n'));console.log('PASS web viewport '+width+', tabs, theme, English and no runtime error');await page.close()}
const staticPage=await browser.newPage({javaScriptEnabled:false,viewport:{width:320,height:900}});
await staticPage.goto(base);
assert.equal(await staticPage.locator('.download-panel:visible').count(),3,'No-JS downloads remain visible');
assert.equal(await staticPage.locator('[data-asset]').count(),36);
assert.equal(await staticPage.locator('header .fox-guide-link').getAttribute('href'),'fox.html');
assert.equal(await staticPage.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false,'No-JS overflow');
await staticPage.close();
console.log('PASS static download fallback');
for(const fixture of [{tag:'v4.9.99',complete:true,expected:'5.1.97'},{tag:'v4.9.985',complete:true,expected:'5.1.97'},{tag:'v4.9.983',complete:true,expected:'5.1.97'},{tag:'v4.8.0',complete:true,expected:'5.1.97'},{tag:'v4.10.0',complete:false,expected:'5.1.97'},{tag:'v4.10.0',complete:true,expected:'5.1.97'},{tag:'v5.0.3',complete:true,expected:'5.1.97'},{tag:'v5.0.8',complete:true,expected:'5.1.97'},{tag:'v5.1.1',complete:true,expected:'5.1.97'},{tag:'v5.1.2',complete:true,expected:'5.1.97'},{tag:'v5.1.4',complete:true,expected:'5.1.97'},{tag:'v5.1.5',complete:true,expected:'5.1.97'},{tag:'v5.1.9',complete:true,expected:'5.1.97'},{tag:'v5.1.91',complete:true,expected:'5.1.97'},{tag:'v5.1.92',complete:true,expected:'5.1.97'},{tag:'v5.1.93',complete:true,expected:'5.1.97'},{tag:'v5.1.94',complete:true,expected:'5.1.97'},{tag:'v5.1.95',complete:true,expected:'5.1.97'},{tag:'v5.1.96',complete:true,expected:'5.1.97'},{tag:'v5.1.97',complete:true,expected:'5.1.97'},{tag:'v5.1.97-rc.1',complete:true,prerelease:true,expected:'5.1.97'}]){
 const page=await browser.newPage();
 let metadataRequests=0;
 await page.route('https://api.github.com/**',async route=>{
  metadataRequests++;
  const html=fs.readFileSync(path.join(root,'index.html'),'utf8');
  const names=[...html.matchAll(/data-asset="([^"]+)"/g)].map(m=>m[1]);
  const version=fixture.tag.slice(1);
  const assets=(fixture.complete?names:names.slice(0,1)).map(suffix=>{const name=`DicodePing-${version}-${suffix}`;return {name,size:1048576,browser_download_url:`https://github.com/mcodersir/dicodePing/releases/download/${fixture.tag}/${name}`}});
  await route.fulfill({json:{tag_name:fixture.tag,draft:false,prerelease:fixture.prerelease??false,html_url:`https://github.com/mcodersir/dicodePing/releases/tag/${fixture.tag}`,assets}});
 });
 await page.goto(base);await page.waitForLoadState('networkidle');
 if(metadataRequests!==0)throw Error('Pinned stable links must not consume mutable release metadata');
 const versions=await page.locator('.version').allTextContents();if(versions.some(v=>v!==fixture.expected))throw Error('Stale or incomplete metadata overwrote pinned release');
 const hrefs=await page.locator('.asset').evaluateAll(nodes=>nodes.map(n=>n.href));if(hrefs.some(h=>!h.includes(`/${'v'+fixture.expected}/DicodePing-${fixture.expected}-`)))throw Error('Download editions mixed after API response');
 await page.close();console.log('PASS release metadata guard '+fixture.tag+' complete='+fixture.complete);
}
}finally{await browser.close();server.close()}})().catch(e=>{console.error(e);process.exit(1)});
