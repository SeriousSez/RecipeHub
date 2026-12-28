// Run after studio.cjs against the same disposable -Net10 -Studio -Serve database.
const {run,browserPage,site,api} = require('./collections.cjs');
const assert = require('node:assert/strict');
const fs=require('node:fs');
const out=process.env.WEBSITE_SHOTS || 'review/profile-release1/';
fs.mkdirSync(out,{recursive:true});
const uuid=()=>crypto.randomUUID();
const log=name=>console.log('PASS',name);
const examples=[
  ['anna','editorial','Recipes','recipes','From my recipe box','Weeknight staples and slow Sunday favourites.'],
  ['liva','nordic','Field notes','field-notes','At the market','A small photographic diary of early mornings in Aarhus.'],
  ['theo','midnight','Supper club','supper-club','One more slice','Notes from the midnight kitchen.'],
  ['ines','mediterranean','About','about','At my grandmother’s table','In Valencia, the best stories always start in the kitchen.']
];
const assets=[
  ['1482049016688','Soft eggs on rye'],['1473093295043','Pesto farfalle'],
  ['1476224203421','Garlic bread with greens'],['1540189549336','Garden salad'],
  ['1513104890138','Rosemary pizza'],['1490645935967','A table set for brunch']
];
async function shot(p,name,fullPage=false){
  await p.evaluate(async()=>{
    await document.fonts.ready;
    await Promise.all([...document.images].filter(i=>i.getBoundingClientRect().width && i.src).map(i=>{i.loading='eager';return i.decode();}));
  });
  await p.waitForTimeout(250);
  assert(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'overflow '+name);
  assert(!/\b(studio|books)\.\w+/.test(await p.locator('body').innerText()),'missing translation '+name);
  await p.screenshot({path:out+name+'.jpg',quality:92,fullPage});
  log(name);
}
async function request(browser,user){
  const login=await browser.newPage();
  const session=await (await login.request.post(api+'/auth/login',{data:{identity:user+'@example.invalid',password:'Testpass1'}})).json();
  return async(method,url,data)=>{
    const res=await login.request.fetch(api+url,{method,headers:{Authorization:'Bearer '+session.authToken},data});
    assert.equal(res.status(),200,url+' '+(await res.text()).slice(0,200));
    return res.json();
  };
}
async function seed(browser,[user,theme,title,slug,heading,description]){
  const req=await request(browser,user);
  const {version,document:doc}=await req('GET','/sites/draft');
  const home=doc.pages.find(p=>p.id===doc.homeId);
  const available=(await req('GET','/sites/photos')).photos;
  const photos=[];
  for(const [prefix,alt] of assets){
    let asset=available.find(p=>p.alt===alt);
    if(!asset){
      const file=fs.readdirSync('.build/photos').find(f=>f.startsWith(prefix));
      asset=await req('POST','/sites/photos',{photo:fs.readFileSync('.build/photos/'+file).toString('base64')});
      await req('PUT','/sites/photos/'+asset.id,{alt,caption:alt});
    }
    photos.push({photoId:asset.id,alt,caption:alt,crop:'auto',x:50,y:50});
  }
  const block=(kind,values={})=>({id:uuid(),kind,...values});
  const page=(title,slug,blocks)=>({id:uuid(),title,slug,blocks,published:true,hidden:false,noIndex:false,description:'',metaTitle:''});
  const hero=block('hero',{heading,body:description,layout:'centered',align:'center'});
  const book=home.blocks.find(b=>b.kind==='books');
  const recipes=home.blocks.find(b=>b.kind==='recipes');
  const about=home.blocks.find(b=>b.kind==='about');
  const quote=(body,heading)=>block('quote',{body,heading});
  const split=(i,heading,body,layout='left')=>block('split',{photoId:photos[i].photoId,alt:photos[i].alt,heading,body,layout,crop:'portrait'});
  const gallery=(images,layout='masonry')=>block('gallery',{images,layout});
  const contents={
    anna:[hero,block('search'),block('categories',{heading:'Browse by category'}),{...book,id:uuid(),layout:'carousel',heading:'Cookbook shelf'}],
    liva:[hero,gallery(photos.map((im,i)=>({...im,crop:['portrait','landscape','square'][i%3]}))),
      quote('At seven the market smells of dill, coffee and wet stone.','Aarhus · Saturday')],
    theo:[{...hero,layout:'full',photoId:photos[4].photoId,alt:photos[4].alt,subtitle:'FRIDAY   /   22.00'},
      {...recipes,id:uuid(),layout:'carousel',heading:'On the menu'},split(2,'The last course','Toast the bread in the cooling oven. Rub it with garlic while it is still warm.','right')],
    ines:[{...hero,layout:'arch',photoId:photos[1].photoId,alt:photos[1].alt,subtitle:'Valencia  /  Spain'},
      quote('La mesa siempre tiene sitio para uno más.','Inés Vidal'),
      split(3,'What I bring home','A bag of herbs, good tomatoes, the first handful of spring peas. A little olive oil ties it all together.')]
  };
  const sub=page(title,slug,contents[user]);
  sub.description=description;
  sub.shareId=photos[user==='theo'?4:1].photoId;
  const second=page(user==='anna'?'Journal':'Cookbooks',user==='anna'?'journal':'my-books',
    user==='anna'?[split(0,'The quiet hour','Sunday starts with the sound of the kettle and a pan of water just about to boil.'),
      gallery([photos[0],photos[1],photos[2]],'grid')]:[{...book,id:uuid(),layout:'editorial',heading:'From the shelf'}]);
  const privatePage={...page('Unfinished notes','draft-notes',[block('text',{body:'Only in Studio'})]),published:false};
  doc.pages=[home,sub,second,privatePage];
  const item=(page,label=page.title,extra={})=>({id:uuid(),kind:'page',label,pageId:page.id,...extra});
  const group={kind:'group',id:uuid(),label:'Explore'};
  const more=item(second,second.title,user==='anna'?{parentId:group.id}:{});
  doc.navigation=[item(home,'Home'),item(sub),...(user==='anna'?[group]:[]),more,
    item(home,user==='ines'?'My kitchen':'About me',{sectionId:about.id,...(user==='anna'?{parentId:group.id}:{})}),item(privatePage)];
  if(user==='anna'){
    const books=await req('GET','/collections');
    doc.navigation.push({id:uuid(),kind:'book',label:'At my table',bookId:books.find(b=>b.slug==='at-my-table').id,parentId:group.id});
  }
  doc.settings={align:user==='liva'?'right':'center',sticky:user==='anna',footer:user==='theo'?'stacked':'inline',
    footerText:doc.title+'   ·   '+({anna:'Copenhagen',liva:'Aarhus',theo:'The supper club',ines:'Valencia'})[user],social:[]};
  const edition=await req('POST','/sites/publish',{document:doc,version});
  assert(edition.history.length>=2);
  log(theme+' three live pages and private notes');
}
async function visitor(browser,[user,theme,title,slug,heading]){
  for(const mobile of [false,true]){
    const p=await browserPage(browser,mobile);
    const suffix=mobile?'-mobile-da':'-desktop-en';
    await p.goto(site+'/@'+user);
    await p.locator('app-site-page h1').first().waitFor();
    assert.equal(await p.locator('nav').filter({hasText:'Unfinished notes'}).count(),0);
    await shot(p,theme+suffix);
    if(mobile)await p.locator('app-site-page .toggle').click();
    if(user==='anna'){
      const group=p.locator('app-site-page .group button');
      await group.focus();await p.keyboard.press('Enter');
      await p.locator('app-site-page .dropdown').waitFor();
      assert.equal(await p.locator('app-site-page .dropdown a').count(),3);
      await shot(p,'dropdown'+suffix);
      await p.keyboard.press('Escape');
      assert.equal(await group.getAttribute('aria-expanded'),'false');
    }
    await p.locator('app-site-page nav').getByText(title,{exact:true}).click();
    await p.getByRole('heading',{name:heading,exact:true}).waitFor();
    assert.equal(p.url(),site+'/@'+user+'/'+slug);
    assert.equal(await p.locator('link[rel=canonical]').getAttribute('href'),p.url());
    assert.match(await p.locator('meta[property="og:image"]').getAttribute('content'),/photos/);
    await shot(p,theme+'-inside'+suffix,true);
    if(user==='anna'){
      await p.locator('.query').fill('pizza');
      assert.equal(await p.locator('[data-kind=search] .tile').count(),1);
      const filters=p.locator('.filters button');
      assert(await filters.count()>1);
      await filters.last().click();
      assert.equal(await p.locator('[data-kind=categories] .tile').count(),1);
      await p.emulateMedia({reducedMotion:'reduce'});
      await p.locator('.arrows button').last().press('Enter');
      assert(await p.locator('[data-layout=carousel] .tiles').evaluate(el=>el.scrollLeft>0 || el.scrollWidth===el.clientWidth));
      log('keyboard dropdown, title search, category filter and reduced motion carousel');
    }
    await p.close();
  }
}
async function editor(browser,mobile=false){
  const p=await browserPage(browser,mobile,true,'anna');
  p.on('dialog',d=>d.accept());
  await p.goto(site+'/studio');
  await p.locator('.canvas .banner').waitFor();
  await p.locator('.canvas .tile').first().waitFor();
  return p;
}
async function studio(browser){
  const p=await editor(browser);
  await shot(p,'studio-desktop');
  await p.locator('.openPages').click();
  const w=p.locator('app-site-pages');
  await w.locator('[data-page=recipes]').click();
  await w.locator('summary').first().click();
  await shot(p,'studio-pages');
  await w.locator('[data-copy]').click();
  await w.locator('[data-title]').fill('Seasonal ideas');
  await w.locator('[data-slug]').fill('collections');
  await w.locator('[role=alert]').waitFor();
  await w.locator('[data-slug]').fill('seasonal-ideas');
  await w.locator('[data-live]').check();
  await w.locator('.active button').nth(1).press('Enter');
  await w.locator('[data-delete]').click();
  await w.locator('[data-new]').click();
  await w.locator('[data-delete]').click();
  await w.locator('.tabs button').last().click();
  await w.locator('[data-nav=external]').click();
  await w.locator('[data-item=external] summary').click();
  await w.locator('[data-item=external] input[type=url]').fill('https://example.org/');
  await w.locator('[data-item=external] .danger').click();
  await w.locator('[data-item=page] summary').nth(2).click();
  await shot(p,'studio-navigation');
  await p.keyboard.press('Escape');
  await p.locator('.save:enabled').click();
  await p.getByText('Draft saved',{exact:true}).waitFor();
  await p.locator('.openMedia').click();
  await p.locator('.thumbs img').first().waitFor();
  await p.locator('.thumbs button').nth(4).click();
  await shot(p,'studio-media');
  await p.locator('.mediaGrid input[type=search]').fill('farfalle');
  assert.equal(await p.locator('.thumbs button').count(),1);
  await p.locator('dialog[open] .dialogHead button').click();
  await p.locator('.openHistory').click();
  await shot(p,'studio-history');
  await p.locator('.editions button').last().click();
  await p.locator('.focused .banner').waitFor();
  await p.locator('.toolbar .publish').click();
  await p.getByText('Draft restored',{exact:true}).waitFor();
  assert.equal((await p.request.get(api+'/sites/public/anna?slug=recipes')).status(),200);
  await p.locator('.left button.restore').first().click();
  await p.locator('.pagebar option').filter({hasText:'Recipes'}).waitFor({state:'attached'});
  await p.close();
  log('UI create, copy, reserved slug, reorder, delete, navigation, media search, preview and restore without publishing');
  const phone=await editor(browser,true);
  await shot(phone,'studio-mobile-da');
  await phone.locator('.openPages').click();
  await shot(phone,'studio-pages-mobile-da');
  await phone.close();
}
async function recover(browser){
  const p=await editor(browser);
  await p.locator('.canvas h1').first().fill('Recovered only by Anna');
  const local=await p.evaluate(()=>Object.fromEntries(Object.entries(localStorage).filter(([k])=>k.startsWith('recipehub:studio:'))));
  assert.equal(Object.keys(local).length,1);
  await p.close();
  // Restore only the browser's persisted draft keys into two new contexts. Each logs in independently.
  for(const user of ['kai','anna']){
    const q=await browserPage(browser,false,true,user);
    q.on('dialog',d=>d.accept());
    await q.addInitScript(entries=>{if(window!==window.top||location.origin!=='http://localhost:4200')return;for(const [k,v] of Object.entries(entries))localStorage.setItem(k,v);},local);
    await q.goto(site+'/studio');
    await q.locator('.canvas h1').first().waitFor();
    if(user==='kai'){
      assert.equal(await q.locator('[data-recover]').count(),0);
      assert(!(await q.locator('body').innerText()).includes('Recovered only by Anna'));
    }else{
      await q.locator('[data-recover]').waitFor();
      await shot(q,'studio-recovery');
      await q.locator('[data-recover]').click();
      assert.equal(await q.locator('.canvas h1').first().innerText(),'Recovered only by Anna');
      await q.getByText('Draft saved',{exact:true}).waitFor();
      await q.locator('.left button.restore').first().click();
      await q.getByText('Draft restored',{exact:true}).waitFor();
    }
    await q.close();
  }
  log('close, account change, recovery from persisted edits and private save');
}
async function advanced(browser){
  const p=await editor(browser);
  const remote=await request(browser,'anna');
  const draft=async()=>remote('GET','/sites/draft');
  const store=async()=>{const r=p.waitForResponse(r=>r.url().endsWith('/sites/draft') && r.request().method()==='PUT');await p.locator('.save:enabled').click();return (await r).status();};
  await p.locator('[data-add=gallery]').click();
  await p.locator('.right .restore').click();
  await p.locator('.thumbs button').nth(3).click();
  await p.locator('[data-use]').click();
  await p.locator('.right .fold summary').click();
  await p.locator('.right .fold select').selectOption('portrait');
  await p.locator('.right input[type=range]').first().press('ArrowRight');
  assert.equal(await store(),200);
  const gallery=(await draft()).document.pages[0].blocks.at(-1);
  assert.equal(gallery.images[0].x,51);
  assert.equal(gallery.images[0].crop,'portrait');
  await p.locator('.right .fold summary').click();
  await p.locator('[data-add=video]').click();
  await p.locator('.right input[type=url]').fill('https://youtu.be/abcd1234_Z-');
  assert.equal(await store(),200);
  await p.locator('.toolbar .preview').click();
  const play=p.locator('.focused [data-kind=video] button');
  await play.waitFor();
  assert.equal(await p.locator('iframe').count(),0);
  await play.click();
  const iframe=p.locator('app-site-page iframe');
  assert.equal(await iframe.getAttribute('src'),'https://www.youtube-nocookie.com/embed/abcd1234_Z-');
  await p.locator('.toolbar .preview').click();
  await p.locator('.left button.restore').first().click();
  await p.getByText('Draft restored',{exact:true}).waitFor();
  const base=await draft();
  await remote('PUT','/sites/draft',{version:base.version,document:{...base.document,title:'Changed elsewhere'}});
  await p.locator('.canvas h1').first().fill('Unsaved on this device');
  assert.equal(await store(),409);
  await p.locator('.warning').getByText('Reload',{exact:true}).click();
  await p.locator('[data-recover]').waitFor();
  assert.equal((await draft()).document.title,'Changed elsewhere');
  await p.locator('[data-discard]').click();
  await p.locator('.left button.restore').first().click();
  await p.getByText('Draft restored',{exact:true}).waitFor();
  await p.close();
  log('reuse, crop, focal point, consent-gated iframe, version conflict and explicit discard');
}
async function aliases(browser){
  const req=await request(browser,'anna');
  const snapshot=await req('GET','/sites/draft');
  const doc=structuredClone(snapshot.document);
  const target=doc.pages.find(page=>page.slug==='journal');
  target.slug='letters';
  const renamed=await req('POST','/sites/publish',{document:doc,version:snapshot.version});
  try {
    const p=await browserPage(browser);
    await p.goto(site+'/@anna/journal');
    await p.waitForURL(site+'/@anna/letters');
    await p.getByRole('heading',{name:'The quiet hour'}).waitFor();
    assert.equal(await p.locator('link[rel=canonical]').getAttribute('href'),site+'/@anna/letters');
    await p.locator('app-site-page .group button').click();
    await p.locator('app-site-page .dropdown a').filter({hasText:'About me'}).click();
    await p.locator('app-site-page .about').waitFor();
    assert.match(p.url(),/\/@anna#section-/);
    await p.close();
    log('old slug redirects to the current canonical route and cross-page section link resolves');
  } finally {await req('POST','/sites/publish',{version:renamed.version,document:snapshot.document});}
}
async function refinements(browser){
  const editor=await browserPage(browser,false,true);
  await editor.goto(site+'/studio');
  await editor.locator('.canvas h1').first().waitFor();
  await editor.locator('.left .switches button').last().click();
  await editor.locator('.template').first().focus();
  await editor.keyboard.press('Tab');
  assert(await editor.locator('.template').nth(1).evaluate(e=>e===document.activeElement && getComputedStyle(e).outlineStyle!=='none'));
  for(const sample of await editor.locator('.siteSample').all()){
    const rect=await sample.boundingBox();
    assert(rect.width>130 && rect.height>100);
  }
  await shot(editor,'template-previews');
  await editor.locator('.template').last().scrollIntoViewIfNeeded();
  await shot(editor,'template-previews-lower');
  await editor.close();
  const req=await request(browser,'kai');
  const recipe=(await req('GET','/recipe/visibility')).find(r=>r.title.includes('Soft eggs'));
  for(const mobile of [false,true]){
    const p=await browserPage(browser,mobile,true,'kai');
    p.on('dialog',d=>d.accept());
    await p.goto(site+'/recipe/soft-eggs-on-rye--'+recipe.id+'?edit=true');
    const control=p.locator('.inEditor .change');
    await control.waitFor();
    await control.scrollIntoViewIfNeeded();
    await control.focus();
    await p.keyboard.press('Enter');
    await p.locator('.inEditor [role=status]').filter({hasText:/Private|Privat/i}).waitFor();
    await shot(p,'recipe-edit-'+(mobile?'mobile-da':'desktop-en'));
    assert(!(await (await p.request.get(api+'/recipe/getall')).text()).includes('Soft eggs'));
    await control.click();
    await p.locator('.inEditor [role=status]').filter({hasText:/Public|Offentlig/i}).waitFor();
    await p.close();
  }
  log('template preview dimensions, keyboard focus, recipe editing visibility and withdrawal');
}
async function visibility(browser){
  const p=await browserPage(browser,false,true,'kai');
  p.on('dialog',d=>d.accept());
  await p.goto(site+'/visibility');
  const row=p.locator('.entry').filter({hasText:'Soft eggs'});
  await row.locator('.change').click();
  await row.getByText('Private',{exact:true}).waitFor();
  await shot(p,'recipe-visibility');
  await row.locator('.viewCopy').click();
  await p.locator('article img').waitFor();
  assert(!(await (await p.request.get(api+'/recipe/getall')).text()).includes('Soft eggs'));
  await row.locator('.change').click();
  await row.getByText('Public',{exact:true}).waitFor();
  await p.close();
  log('creator withdrawal, private copy and republication');
}
run(async browser=>{
  const selected=key=>!process.argv.slice(2).some(a=>!a.startsWith('--'))||process.argv.includes(key);
  if(selected('seed'))for(const demo of examples)await seed(browser,demo);
  if(selected('visitor'))for(const demo of examples)await visitor(browser,demo);
  if(selected('studio'))await studio(browser);
  if(selected('recovery'))await recover(browser);
  if(selected('advanced'))await advanced(browser);
  if(selected('aliases'))await aliases(browser);
  if(selected('visibility'))await visibility(browser);
  if(selected('refinements'))await refinements(browser);
}).catch(error=>{console.error(error);process.exitCode=1;});
