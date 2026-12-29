// Run against run.ps1 -Studio -Serve -Net10 and the production Angular build.
const {run,browserPage,site,api} = require('./collections.cjs');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const out = process.env.STUDIO_SHOTS || 'review/profile/';
const bin = 'tests/RecipeHub.GroceryChecks/bin/Release/net10.0/';
fs.mkdirSync(out,{recursive:true});
const photo = prefix => '.build/photos/' + fs.readdirSync('.build/photos').find(f=>f.startsWith(prefix));
const demos = [
  ['anna','editorial','The Sunday Table','A long lunch at home','From Anna’s kitchen  /  Copenhagen','A bowl of pasta, something green and a table with room for one more. These are the recipes I keep coming back to.','1490645935967'],
  ['liva','nordic','Salt & Stilk','Green, in season','Liva Dahl  /  Aarhus','Simple ideas from the market, one season at a time.','1540189549336'],
  ['theo','midnight','After Hours','Dinner after dark','Theo North  ·  The supper club','A few friends, a hot oven and nowhere else to be.','1513104890138'],
  ['ines','mediterranean','Casa Inés','The sun on our plates','Inés Vidal  ·  Valencia','Fresh basil, bright tomatoes, a generous pour of olive oil. Come cook with me.','1473093295043']
];
const btn = (p,name) => p.getByRole('button',{name,exact:true});
const log = msg => console.log('PASS',msg);
async function shot(p,name,fullPage=false) {
  await p.evaluate(async () => {
    await document.fonts.ready;
    await Promise.all([...document.images].filter(im=>im.getBoundingClientRect().width).map(im=>{ im.loading='eager';return im.decode(); }));
  });
  await p.waitForTimeout(200);
  assert(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'overflow '+name);
  assert(!/\b(studio|books)\.\w+/.test(await p.locator('body').innerText()),'untranslated '+name);
  await p.screenshot({path:out+name+'.jpg',quality:92,fullPage});
  log(name);
}
async function owner(browser,user,mobile=false) {
  const p = await browserPage(browser,mobile,true,user);
  p.setDefaultTimeout(11000);
  await p.goto(site+'/studio');
  await p.locator('.canvas h1').waitFor();
  await p.locator('.warning').waitFor({state:'hidden'});
  return p;
}
async function saving(p,selector,endpoint) {
  await p.locator('.toolbar .save:enabled').waitFor();
  const response = p.waitForResponse(r=>r.url().includes('/sites/'+endpoint) && ['POST','PUT'].includes(r.request().method()));
  await p.locator(selector).click();
  const res = await response;
  assert.equal(res.status(),200,endpoint+' '+(await res.text()).slice(0,100));
  await p.locator('.toolbar .save:enabled').waitFor();
  return res.json();
}
async function choose(p,key) {
  await btn(p,'Templates').click();
  const card=p.locator('[data-theme="'+key+'"].template');
  if (key==='editorial') {
    await shot(p,'editor-templates');
    p.once('dialog',d=>d.dismiss());
    await card.click();
    assert.equal(await p.locator('article[data-header]').getAttribute('data-space'),'medium');
    log('custom draft retained on cancelled template change');
  }
  p.on('dialog',d=>d.accept());
  await card.click();
  await p.locator('.heading').waitFor();
}
async function upload(p,prefix) {
  const uploaded = p.waitForResponse(r=>r.url()===api+'/sites/photos' && r.request().method()==='POST');
  await p.locator('input[type=file]').setInputFiles(photo(prefix));
  assert.equal((await uploaded).status(),200);
  await p.locator('.banner').waitFor();
}
async function publish(p) { await saving(p,'.publish','publish'); }
async function openPublic(browser,user,mobile=false,alias=false) {
  const p = await browserPage(browser,mobile);
  await p.goto(site+(alias?'/profile/':'/@')+user);
  await p.locator('app-site-page h1').waitFor();
  assert.equal(await p.evaluate(()=>localStorage.getItem('authToken')),null);
  return p;
}
async function capture(browser,demo) {
  const [user,key,title,heading] = demo;
  for (const mobile of [false,true]) {
    const p = await openPublic(browser,user,mobile,mobile);
    assert.equal(await p.locator('app-site-page h1').innerText(),heading);
    assert((await p.title()).includes(title));
    assert.equal(await p.locator('meta[property="og:title"]').getAttribute('content'), title);
    assert.equal(await p.locator('app-header').isVisible(),false);
    assert(await p.locator('app-site-page .tile').count()>=3);
    const name=key+(mobile?'-mobile-da':'-desktop-en');
    await shot(p,name);
    await shot(p,name+'-full',true);
    if (!mobile && user==='anna') {
      await p.evaluate(()=>{Object.defineProperty(navigator,'share',{value:undefined});
        Object.defineProperty(navigator,'clipboard',{value:{writeText:async url=>window.copied=url}})});
      await p.locator('.sharing').click();
      await p.getByText('Link copied').waitFor();
      assert.equal(await p.evaluate(()=>window.copied),site+'/@anna');
      assert.match(await p.locator('.tile .recipe-destination').first().getAttribute('href'),/^\/recipe\//);
      assert.match(await p.locator('[data-kind=books] .tile').first().getAttribute('href'),/^\/@anna\/collections\//);
      log('anonymous metadata, share fallback and original links');
    }
    await p.close();
  }
}
async function editorShots(browser) {
  const p=await owner(browser,'anna');
  await p.locator('.banner').waitFor();
  await p.locator('.tiles img').first().waitFor();
  await shot(p,'editor-desktop-en');
  await btn(p,'Design').click();
  await shot(p,'editor-design');
  await btn(p,'Mobile').click();
  await shot(p,'editor-mobile-preview');
  await btn(p,'Preview').click();
  await p.locator('.focused .banner').waitFor();
  assert.equal(await p.locator('aside').count(),0);
  await shot(p,'private-preview');
  await p.close();
  const phone=await owner(browser,'anna',true);
  await btn(phone,'Mobil').click();
  await phone.locator('.banner').waitFor();
  await shot(phone,'editor-mobile-da');
  await btn(phone,'Egenskaber').click();
  await shot(phone,'properties-mobile-da');
  await phone.close();
}
async function anna(browser) {
  const p=await owner(browser,'anna');
  const before=await browserPage(browser);
  await before.goto(site+'/@anna');
  await before.locator('.public-profile-recipe').first().waitFor();
  const old=await before.locator('.public-profile-page').innerText();
  await choose(p,'editorial');
  const [, ,title,heading,sub,body,prefix]=demos[0];
  await btn(p,'Design').click();
  await p.locator('.right input[maxlength="100"]').fill(title);
  await p.locator('[data-control=bodyFont]').selectOption('modern');
  await p.locator('[data-control=accent]').fill('#914129');
  await btn(p,'Properties').click();
  await upload(p,prefix);
  await p.locator('input[maxlength="240"]').fill('Garden salad and fresh vegetables on a wooden table');
  await p.locator('[data-field=subtitle]').fill(sub);
  await p.locator('[data-field=body]').fill(body);
  const inline=p.locator('.opening h1');
  await inline.click();
  await inline.fill(heading);
  assert.equal(await p.locator('input[data-field=heading]').inputValue(),heading);
  await btn(p,'Undo').click();
  assert.equal(await inline.innerText(),'Anna Lind');
  await btn(p,'Redo').click();
  assert.equal(await inline.innerText(),heading);
  await p.getByText('Add a link',{exact:false}).click();
  await p.locator('.right input[maxlength="60"]').fill('Explore recipes');
  await p.locator('input[placeholder="https://"]').fill('#recipes');
  log('template, fonts, accent, cover, inline editing, undo and redo');
  await p.locator('[data-add=recipes]').click();
  await p.locator('[data-field=heading]').fill('From Kai’s kitchen');
  await p.locator('[data-field=scope]').selectOption('others');
  await p.locator('input[type=search]').fill('Kai');
  for(const name of ['Roast squash soup','Soft eggs on rye','Sourdough with garlic butter'])
    await p.locator('.result').filter({hasText:name}).click();
  await p.locator('.tiles .credit').filter({hasText:'kai'}).first().waitFor();
  await shot(p,'editor-curation');
  const layers=p.locator('.layer');
  await layers.last().dragTo(layers.nth(2));
  assert.equal(await layers.nth(2).locator('.pick').getAttribute('data-kind'),'recipes');
  await layers.nth(2).getByRole('button',{name:'Move down Recipes'}).press('Enter');
  await layers.nth(3).getByRole('button',{name:'Move up Recipes'}).press('Enter');
  await p.locator('.layer .pick').filter({hasText:'Collections'}).click();
  await p.locator('.result').filter({hasText:'The garden bowl'}).click();
  assert.equal(await p.locator('.right .ordered').count(),3);
  await p.locator('.ordered').last().getByRole('button',{name:'Move up'}).click();
  await p.locator('.result').filter({hasText:'Slow Sundays'}).click();
  await p.locator('.layer .pick').filter({hasText:'Featured recipe'}).click();
  await p.locator('.heading .remove').click();
  await p.locator('[data-add=image]').click();
  await upload(p,'1482049016688');
  await p.locator('figure img').waitFor();
  await p.locator('input[maxlength="240"]').fill('Eggs and rye on a white plate');
  await p.locator('[data-field=body]').fill('Sunday breakfast');
  assert.equal(await p.locator('figure img').getAttribute('alt'),'Eggs and rye on a white plate');
  await p.locator('.heading .remove').click();
  await p.locator('[data-add=divider]').click();
  await p.locator('.right select').last().selectOption('large');
  await p.locator('.gap').waitFor();
  await p.locator('.heading .remove').click();
  await p.locator('[data-add=text]').click();
  await p.locator('[data-field=body]').fill('**Bread** and _butter_');
  await p.locator('.right input[type=color]').fill('#fafafa');
  await btn(p,'Preview').click();
  await p.locator('.prose strong').waitFor();
  assert.equal(await p.locator('.prose em').innerText(),'butter');
  await btn(p,'Edit').click();
  log('image alt text, caption, separator presets and safe text formatting');
  await btn(p,'Duplicate').click();
  await layers.last().locator('.hide').click();
  assert.equal(await p.locator('section[data-kind=text]').count(),1);
  await p.locator('.heading .remove').click();
  await layers.last().locator('.pick').click();
  await p.locator('.heading .remove').click();
  log('manual selections, original authors, collection order, drag, keyboard alternatives, duplicate, hide, remove');
  await p.locator('.layer .pick').first().click();
  await saving(p,'.toolbar .save','draft');
  await p.route('**/sites/draft',async route=>{
    if(route.request().method()==='PUT') return route.fulfill({status:503,body:'Unavailable'});
    return route.continue();
  });
  await p.locator('[data-field=subtitle]').fill('From Anna’s kitchen   ·   Copenhagen');
  await p.getByText('Save failed.',{exact:false}).waitFor();
  await shot(p,'editor-save-recovery');
  await p.unroute('**/sites/draft');
  await btn(p,'Retry save').click();
  await p.getByText('Draft saved',{exact:true}).waitFor();
  await before.reload();
  await before.locator('.public-profile-recipe').first().waitFor();
  assert.equal(await before.locator('.public-profile-page').innerText(),old);
  await shot(before,'legacy-while-draft');
  log('autosave failure, in-memory recovery, private save and unchanged anonymous page');
  await before.close();
  await editorShots(browser);
  await publish(p);
  await capture(browser,demos[0]);
  const visitor=await openPublic(browser,'anna');
  assert.match(await visitor.locator('article[data-header]').innerText(),/Roast squash soup/);
  fs.writeFileSync(bin+'withdraw.fixture','');
  for (let i=0; fs.existsSync(bin+'withdraw.fixture') && i<100; i++) await visitor.waitForTimeout(100);
  assert(!fs.existsSync(bin+'withdraw.fixture'),'fixture committed withdrawal');
  const visible = await visitor.request.get(api+'/sites/public/anna?language=English');
  assert.equal(visible.status(),200);
  assert(!(await visible.text()).includes('Roast squash soup'));
  await visitor.reload();
  await visitor.locator('.tile').first().waitFor();
  assert(!/Roast squash soup/.test(await visitor.locator('body').innerText()));
  assert.equal(await visitor.locator('[data-kind=recipes]').nth(1).locator('.tile').count(),2);
  await shot(visitor,'withdrawn',true);
  log('withdrawn recipe removed after anonymous refresh');
  await p.locator('[data-field=heading]').fill('A temporary second edition');
  await publish(p);
  await visitor.reload();
  await visitor.getByRole('heading',{name:'A temporary second edition'}).waitFor();
  await saving(p,'.left button.restore:last-of-type','restore/previous');
  assert.equal(await inline.innerText(),heading);
  await visitor.reload();
  await visitor.getByRole('heading',{name:'A temporary second edition'}).waitFor();
  await publish(p);
  await visitor.reload();
  await visitor.getByRole('heading',{name:heading}).waitFor();
  assert(!/Roast squash soup/.test(await visitor.locator('body').innerText()));
  await shot(visitor,'restored');
  log('restore previous into private draft, explicit republication and withdrawal still enforced');
  await visitor.close();
  await p.close();
}
async function example(browser,demo) {
  const [user,key,title,heading,sub,body,prefix] = demo;
  const p=await owner(browser,user);
  await choose(p,key);
  await upload(p,prefix);
  await p.locator('[data-field=heading]').fill(heading);
  await p.locator('[data-field=subtitle]').fill(sub);
  await p.locator('[data-field=body]').fill(body);
  await p.locator('input[maxlength="240"]').fill(heading);
  await btn(p,'Design').click();
  await p.locator('.right input[maxlength="100"]').fill(title);
  await p.locator('.layer .pick').filter({hasText:'About'}).click();
  await p.locator('[data-field=body]').fill({
    liva:'I cook in Aarhus, where my shopping list starts with whatever looks good at the market. I like rye bread, sharp dressings and very cold butter.',
    theo:'I work late and cook later. My favourite meals start when the last guest arrives. Here are a few ideas from my little supper club.',
    ines:'I learned to cook in a busy kitchen near the sea. Every Saturday, we still pull an extra chair up to the table.'
  }[user]);
  await p.locator('.layer .pick').filter({hasText:'Recipes'}).click();
  await p.locator('[data-field=source]').selectOption('manual');
  const picks={
    liva:['Soft eggs','Basil pesto','Crunchy','Sourdough'],
    theo:['Sourdough','Rosemary pizza'],
    ines:['Basil pesto','Soft eggs','Rosemary pizza','Crunchy']
  };
  for (const name of picks[user]) await p.locator('.result').filter({hasText:name}).click();
  if (user==='theo') {
    await p.locator('[data-add=featured]').click();
    await p.locator('.result').filter({hasText:'Soft eggs'}).click();
    await p.locator('[data-field=body]').fill('For the morning after, with a good, strong coffee.');
    await p.locator('.layer').last().dragTo(p.locator('.layer').nth(1));
  }
  await publish(p);
  await p.close();
  await capture(browser,demo);
}
run(async browser=>{
  if(process.argv.includes('--editor')) return editorShots(browser);
  if(process.argv.includes('--capture')) {
    for(const demo of demos) await capture(browser,demo);
    return;
  }
  if(!process.argv.includes('--others')) await anna(browser);
  for (const demo of demos.slice(1)) await example(browser,demo);
}).catch(err=>{ console.error(err); process.exitCode=1; });
