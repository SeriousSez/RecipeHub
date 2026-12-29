// Run from the worktree root against run.ps1 -Collections -Serve. Only loopback requests by default.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const dist = path.resolve('RecipeHub/dist/RecipeHub/browser');
const site = 'http://localhost:4200';
const api = 'http://127.0.0.1:55893';
const out = process.env.COLLECTION_SHOTS || 'review/collections/';
const errors = [];
fs.mkdirSync(out, { recursive: true });

async function browserPage(browser, mobile = false, auth = false, user = 'anna') {
  const page = await browser.newPage({ viewport: mobile ? { width:390, height:844 } : { width:1440, height:960 },
    isMobile: mobile, hasTouch: mobile, locale: mobile ? 'da-DK' : 'en-US', serviceWorkers:'block' });
  page.setDefaultTimeout(9000);
  page.on('pageerror', e => errors.push(e.message));
  page.on('console', m => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) console.log(m.text().slice(0,250)); });
  page.on('response', r => { if (r.status() >= 400 && r.url().startsWith(api)) console.log('HTTP', r.status(), new URL(r.url()).pathname); });
  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    if (url.origin === api || url.origin === site) return route.continue();
    if (process.argv.includes('--icons') && route.request().method() === 'GET' &&
        ['https://kit.fontawesome.com', 'https://ka-f.fontawesome.com', 'https://use.fontawesome.com'].includes(url.origin))
      return route.continue();
    return route.abort();
  });
  const session = auth ? await (await page.request.post(api + '/auth/login',
    { data: { identity:user+'@example.invalid', password:'Testpass1' } })).json() : null;
  await page.addInitScript(({ session, mobile, site }) => {
    if (window !== window.top || location.origin !== site) return;
    localStorage.setItem('recipehub-guide-hint-dismissed','true');
    localStorage.setItem('recipehub-ui-language',mobile ? 'da' : 'en');
    if (session) {
      localStorage.setItem('userId',session.id);
      for (const key of ['userName','email','authToken']) localStorage.setItem(key,session[key]);
    }
  }, { session, mobile, site });
  return page;
}

async function shot(p, name) {
  await p.evaluate(async () => {
    await document.fonts.ready;
    await Promise.all([...document.images].map(img => { img.loading = 'eager'; return img.decode(); }));
  });
  await p.waitForTimeout(300);
  assert(await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'overflow ' + name);
  assert(!/\bbooks\.\w+/.test(await p.locator('body').innerText()), 'missing translation ' + name);
  const viewport = p.viewportSize();
  if (name.startsWith('cookbook') || name.startsWith('profile'))
    await p.screenshot({path:out + name + '-viewport.jpg',quality:90});
  // Resize vertically for the full scroll-length view so the fixed navigation stays at the bottom.
  await p.setViewportSize({width:viewport.width,height:await p.evaluate(() => document.documentElement.scrollHeight)});
  await p.screenshot({path:out + name + '.jpg',quality:90,fullPage:true});
  await p.setViewportSize(viewport);
  console.log('PASS', name);
}

async function publicViews(browser, mobile) {
  const p = await browserPage(browser, mobile);
  const suffix = mobile ? '-mobile-da' : '-desktop-en';
  await p.goto(site + '/@anna/collections/at-my-table');
  await p.locator('.spread h1').waitFor();
  assert.equal(await p.locator('.dish').count(),6);
  assert.match(await p.locator('.dish').first().innerText(), mobile ? /Bagt græskarsuppe/ : /Roast squash soup/);
  assert.match(await p.locator('.dish').first().innerText(), /@kai/);
  await shot(p, 'cookbook' + suffix);
  if (!mobile) {
    await p.evaluate(() => {
      Object.defineProperty(navigator,'share',{value:undefined});
      Object.defineProperty(navigator,'clipboard',{value:{writeText:async url => window.testShare = url}});
    });
    await p.locator('.share').click();
    await p.getByText('Link copied').waitFor();
    assert.equal(await p.evaluate(() => window.testShare), site + '/@anna/collections/at-my-table');
  }
  await p.locator('.rule button').last().click();
  await p.locator('.recipes.rows').waitFor();
  if (mobile) await shot(p, 'list' + suffix);
  await p.locator('.opening .actions a').click();
  await p.locator('app-collection-shelf h3').first().waitFor();
  assert.deepEqual(await p.locator('app-collection-shelf h3').allTextContents(), ['At my table','Slow Sundays']);
  assert.equal(await p.locator('.public-profile-recipe').count(),3);
  assert.match(await p.locator('.public-profile-section-heading .public-profile-kicker').innerText(),
    mobile ? /Fremhævede opskrifter/i : /Featured recipes/i);
  await shot(p, 'profile' + suffix);
  await p.locator('.public-profile-section-heading a').click();
  await p.locator('app-cookbook app-collection-shelf h3').first().waitFor();
  assert.equal(await p.locator('app-collection-shelf h3').count(),3);
  if (!mobile) {
    await shot(p, 'shelf' + suffix);
    for (const slug of ['slow-sundays','garden-bowl']) {
      await p.goto(site + '/@anna/collections/' + slug);
      await p.locator('.dish').first().waitFor();
      await shot(p,slug + suffix);
    }
  }
  await p.goto(site + '/profile/anna');
  await p.locator('app-collection-shelf h3').first().waitFor();
  await p.goto(site + '/@anna/collections/no-such-book');
  await p.locator('.paper h1').waitFor();
  assert.equal(await p.locator('.dish').count(),0);
  await p.close();
}

async function workspace(browser) {
  const p = await browserPage(browser,false,true);
  // Remove only synthetic rows left by an interrupted prior run in this fixture.
  const headers = { Authorization:'Bearer ' + (await (await p.request.post(api + '/auth/login',
    { data: { identity:'anna@example.invalid', password:'Testpass1' } })).json()).authToken };
  const existing = await (await p.request.get(api + '/collections',{headers})).json();
  for (const book of existing.filter(x => ['winter-kitchen','spare-copy','browser-empty'].includes(x.slug))) {
    await p.request.delete(api + '/collections/' + book.id + '?version=' + book.version,{headers});
  }
  const empty = await p.request.post(api + '/collections', {headers, data: {
    title:'Empty collection', slug:'browser-empty', visibility:'public', recipeIds:[]
  }});
  assert(empty.ok());
  const emptyBody = await empty.json();
  await p.goto(site + '/@anna/collections/browser-empty');
  await p.getByText('No published recipes in this collection yet.').waitFor();
  assert((await p.request.delete(api + '/collections/' + emptyBody.id + '?version=' + emptyBody.version, {headers})).ok());
  await p.goto(site + '/collections');
  await p.locator('.library article').first().waitFor();
  await shot(p, 'workspace-desktop-en');
  const button = name => p.getByRole('button',{name,exact:true});
  const book = title => p.locator('.library article').filter({ hasText:title });
  const save = () => button('Save collection').click();
  await button('+ New collection').click();
  await p.fill('[name=title]','Winter kitchen');
  await p.fill('[name=description]','First frost favourites');
  await p.selectOption('[name=scope]','others');
  await p.fill('[name=search]','kai');
  await p.locator('.matches .match').nth(2).waitFor();
  await p.locator('.matches input').nth(0).check();
  await p.locator('.matches input').nth(1).check();
  await button('Add selected (2)').click();
  const names = p.locator('.stack li .name');
  const before = await names.allTextContents();
  await p.locator('.stack li').first().dragTo(p.locator('.stack li').last());
  assert.notDeepEqual(await names.allTextContents(),before);
  await p.getByRole('button',{name:/Move up/}).last().press('Enter');
  assert.deepEqual(await names.allTextContents(),before);
  await p.locator('input[type=file]').setInputFiles('RecipeHub/src/assets/images/food-cluster.jpg');
  await p.locator('.preview').waitFor();
  await save();
  await book('Winter kitchen').getByText('Duplicate').click();
  await p.locator('.preview').waitFor();
  assert.equal(await p.locator('[name=visibility]').inputValue(),'private');
  await p.fill('[name=title]','Spare copy');
  await p.getByRole('button',{name:/Remove /}).filter({hasText:'×'}).first().click();
  await button('Remove cover').click();
  await save();
  await book('Spare copy').getByText('Edit collection').click();
  await p.locator('ol li').first().waitFor();
  assert.equal(await names.count(),1);
  assert.equal(await p.locator('.preview').count(),0);
  await button('Delete collection').click();
  await button('Delete collection').click();
  await book('Winter kitchen').waitFor();
  await p.goto(site + '/@anna/collections/at-my-table');
  await p.locator('article .bookmark').first().click();
  await p.locator('dialog[open] .choice').filter({hasText:'Winter kitchen'}).click();
  await p.locator('dialog[open] [aria-live]').waitFor();
  await p.keyboard.press('Escape');
  await p.locator('.dish').first().click();
  await p.locator('.recipe-detail-actions .bookmark[title]').click();
  await p.locator('dialog[open] .choice').first().waitFor();
  await p.keyboard.press('Escape');
  await p.goto(site + '/food-plan');
  await p.locator('.food-plan-recipe-picker').click();
  await p.locator('.recipe-selection-modal select').selectOption({label:'Slow Sundays'});
  await p.locator('.recipe-selection-card').first().waitFor();
  assert.equal(await p.locator('.recipe-selection-card').count(),2);
  await shot(p,'meal-picker-desktop-en');
  await p.locator('.recipe-selection-card').first().click();
  await p.fill('[name=servings]','2');
  const created = p.waitForResponse(r => r.url() === api + '/foodplan' && r.request().method() === 'POST');
  await p.locator('.food-plan-submit').click();
  const meal = await (await created).json();
  assert.equal(meal.servings,2);
  assert.equal(meal.recipe.title,'Soft eggs on rye');
  assert((await p.request.delete(api + '/foodplan/' + meal.id, { headers })).ok());
  await p.goto(site + '/account/profile');
  await p.waitForURL(site + '/studio');
  await p.locator('.openProfile').click();
  await p.locator('app-featured-editor input').first().waitFor();
  assert.equal(await p.locator('app-featured-editor input:checked').count(),2);
  await p.getByRole('button',{name:'Move down At my table'}).click();
  await p.getByRole('button',{name:'Save featured collections'}).click();
  await p.locator('app-featured-editor [role=status]').waitFor();
  assert.equal((await (await p.request.get(api + '/collections/public/anna')).json())[0].slug,'slow-sundays');
  await p.getByRole('button',{name:'Move up At my table'}).click();
  await p.getByRole('button',{name:'Save featured collections'}).click();
  await p.locator('app-featured-editor [role=status]').waitFor();
  await shot(p,'profile-editor-desktop-en');
  await p.goto(site + '/collections');
  await book('Winter kitchen').getByText('Edit collection').click();
  await button('Delete collection').click();
  await button('Delete collection').click();
  await book('At my table').waitFor();
  const mobile = await browserPage(browser,true,true);
  await mobile.goto(site + '/collections');
  await mobile.locator('.library article').filter({hasText:'At my table'}).locator('button').first().click();
  await mobile.locator('.matches .match').first().waitFor();
  await shot(mobile,'editor-mobile-da');
  console.log('PASS owner CRUD, drag, keyboard, copy, save, profile editor and planner');
}

async function run(walkthrough) {
  const server = require('node:http').createServer((req,res) => {
    const url = new URL(req.url, site);
    let file = path.resolve(dist, '.' + url.pathname);
    if (!file.startsWith(dist + path.sep) || !fs.existsSync(file) || !fs.statSync(file).isFile())
      file = path.join(dist,'index.html');
    const mime = { '.js':'application/javascript', '.css':'text/css', '.json':'application/json',
      '.jpg':'image/jpeg', '.png':'image/png', '.html':'text/html; charset=utf-8' };
    res.setHeader('Content-Type',mime[path.extname(file)] || 'application/octet-stream');
    if (file.endsWith('.js')) return res.end(fs.readFileSync(file,'utf8')
      .replaceAll('https://recipes.api.sezginsahin.dk',api).replaceAll('http://localhost:55843',api));
    res.end(fs.readFileSync(file));
  });
  await new Promise((resolve,reject) => server.once('error',reject).listen(4200,'127.0.0.1',resolve));
  if (process.argv.includes('--preview')) { console.log(site + '/@anna'); return; }
  server.unref();
  const browser = await chromium.launch({channel:'chrome'});
  try {
    await walkthrough(browser);
    assert.deepEqual(errors,[]);
  } catch (e) {
    for (const c of browser.contexts()) for (const p of c.pages()) {
      console.log(new URL(p.url()).pathname, (await p.locator('body').innerText()).slice(0,550));
      await p.screenshot({ path:'.build/failure.jpg' });
    }
    console.log(errors);
    throw e;
  } finally { await browser.close(); server.close(); }
}

module.exports = {run, browserPage, site, api};
if (require.main === module) run(async browser => {
  await publicViews(browser,false);
  await publicViews(browser,true);
  await workspace(browser);
}).catch(err => { console.error(err); process.exitCode = 1; });
