// Run from the worktree root with -Net10 -Studio -Serve. Use --before on the baseline, otherwise follow studio.cjs and websites.cjs.
const {run, browserPage, site, api} = require('./collections.cjs');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const before = process.argv.includes('--before');
const dir = 'review/profile2-r1/' + (before ? 'before-' : 'after-');
fs.mkdirSync('review/profile2-r1', {recursive:true});

async function shot(p, name) {
  await p.evaluate(async () => {
    await document.fonts.ready;
    await Promise.all([...document.images].filter(i => i.src && i.getBoundingClientRect().width)
      .map(i => { i.loading = 'eager'; return i.decode(); }));
  });
  await p.waitForTimeout(350);
  assert(await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'overflow ' + name);
  assert(!/\b(studio|books|profile)\.\w+/.test(await p.locator('body').innerText()), 'untranslated ' + name);
  await p.screenshot({path:dir + name + '.jpg',quality:92});
  console.log('PASS', name);
}

async function session(p,user) {
  const result = await p.request.post(api + '/auth/login',{data:{identity:user+'@example.invalid',password:'Testpass1'}});
  assert(result.ok());
  const login = await result.json();
  return async(method,url,data) => {
    const res = await p.request.fetch(api+url,{method,data,headers:{authorization:'Bearer '+login.authToken}});
    assert(res.ok(),url+' '+res.status());
    return res.json();
  };
}

async function destination(p,name) {
  await p.waitForURL(site+'/@'+name);
  await p.locator(name==='kai' ? '.public-profile-page h1' : 'app-site-page h1').first().waitFor();
  assert(!(await p.locator('app-public-profile').innerText()).includes('example.invalid'));
}

async function discover(p,mobile,suffix) {
  const credit = p.locator('.recipe-detail-author a');
  assert.equal(await credit.getAttribute('href'),'/@anna');
  if (mobile) await credit.tap();
  else {
    await credit.focus();
    await p.keyboard.press('Enter');
  }
  await destination(p,'anna');
  await shot(p,'destination'+suffix);
  await p.reload();
  await destination(p,'anna');
  await p.locator('.tile app-creator-credit a[href="/@kai"]').first().click();
  await destination(p,'kai');
  await p.reload();
  await destination(p,'kai');
  await shot(p,'fallback'+suffix);
  await p.goto(site+'/profile/anna');
  await p.locator('app-site-page h1').first().waitFor();
  await p.goto(site+'/@anna/collections/at-my-table');
  const dish = p.locator('.dish').filter({hasText:/farfalle/i}).first();
  await dish.locator('app-creator-credit a').click();
  await destination(p,'anna');
  if (mobile) return;
  await p.goto(site+'/@anna/recipes');
  await p.locator('.query').fill('pizza');
  await p.locator('[data-kind=search] .tile app-creator-credit a').click();
  await destination(p,'anna');
  await p.goto(site+'/@theo');
  await p.locator('.spot app-creator-credit a').first().click();
  await destination(p,'kai');
  await p.goto(site+'/recipes');
  await p.locator('.topbar .theme-toggle').click();
  await p.fill('#recipe-search','pesto');
  const card=p.locator('article.recipe-card');
  await card.first().waitFor();
  await p.waitForFunction(()=>document.querySelectorAll('article.recipe-card').length===1);
  assert.equal(await card.locator('a a,button a').count(),0);
  await card.locator('app-creator-credit a').focus();
  await shot(p,'search-dark-en');
  await p.keyboard.press('Enter');
  await destination(p,'anna');
  await p.goto(site+'/food-plan');
  await p.locator('.food-plan-recipe-picker').click();
  const pick=p.locator('.recipe-selection-card').filter({hasText:/farfalle/i});
  assert.equal(await pick.locator('app-creator-credit a').getAttribute('href'),'/@anna');
  await p.goto(site+'/collections');
  await p.locator('.workspace header .bar a').click();
  await p.locator('app-profile-settings dialog[open]').waitFor();
  await p.locator('app-profile-settings [name=bio]').waitFor();
  await shot(p,'profile-dark-en');
  await p.locator('app-profile-settings .address a[href="/account/settings"]').click();
  await p.locator('#settings-user-name').waitFor();
  assert(await p.locator('#settings-email').isDisabled());
  await p.locator('app-settings a[href="/studio#profile"]').click();
  await p.locator('app-profile-settings [name=bio]').waitFor();
  await p.keyboard.press('Escape');
  await p.locator('.toolbar .back').click();
  await p.locator('#profileDropdown').click();
  await p.locator('[aria-labelledby=profileDropdown] a[href="/account/recipes"]').click();
  await p.locator('app-recipes .my-recipes-page').waitFor();
  await p.locator('#profileDropdown').click();
  await p.locator('[aria-labelledby=profileDropdown] button').click();
  await p.waitForURL(site+'/');
  assert.equal(await p.evaluate(()=>localStorage.getItem('authToken')),null);
  console.log('PASS direct URLs, refresh, original authors, nested controls, keyboard, search and picker');
}

async function listView(browser, mobile) {
  const page = await browserPage(browser,mobile,true,'kai');
  // Exercise the alternate saved preference without changing Kai's account.
  await page.route(api+'/account/getsettings?*', route => route.fulfill({json:{
    preferredLanguage:mobile?'Danish':'English',theme:'Light',recipesTheme:'List',myRecipesTheme:'List'
  }}));
  await page.goto(site+'/recipes');
  const row=page.locator('.recipe-table-shell tbody tr').filter({hasText:/farfalle/i});
  const visible=row.locator('app-creator-credit a:visible');
  await visible.waitFor();
  assert.equal(await visible.count(),1);
  assert.equal(await visible.getAttribute('href'),'/@anna');
  if (mobile) await visible.tap();
  else await visible.click();
  await destination(page,'anna');
  await page.close();
  console.log('PASS independent creator link in '+(mobile?'mobile':'desktop')+' list');
}

async function manage(browser) {
  const p = await browserPage(browser,false,true,'anna');
  p.on('dialog',d=>d.accept());
  const read = await session(p,'anna');
  const guest = await browserPage(browser);
  await guest.goto(site+'/account/profile');
  await guest.waitForURL(/\/login/);
  const old = await read('GET','/account/public-profile');
  const initial = await read('GET','/sites/draft');
  const original = await read('GET','/sites/history/'+initial.publishedVersion);
  await p.goto(site+'/studio');
  const restore = {userId:await p.evaluate(()=>localStorage.getItem('userId')),
    firstName:old.user.firstName,lastName:old.user.lastName,bio:old.bio,profileTheme:old.profileTheme,
    featuredRecipeIds:old.featuredRecipes.map(x=>x.id),isPublic:true};
  const panel=p.locator('app-profile-settings');
  const save = async()=>{
    const done=p.waitForResponse(r=>r.url()===api+'/account/public-profile' && r.request().method()==='PUT');
    await panel.locator('[type=submit]').click();
    assert.equal((await done).status(),200);
    await panel.locator('[role=status]').waitFor();
  };
  try {
    await p.locator('.canvas .tile').first().waitFor();
    await p.locator('.canvas h1').first().fill('Private draft only');
    await p.getByText('Draft saved',{exact:true}).waitFor();
    const draft = await read('GET','/sites/draft');
    await p.locator('.openProfile').click();
    await panel.locator('[name=isPublic]').uncheck();
    await panel.locator('[name=bio]').fill('An updated biography');
    await panel.locator('[name=firstName]').fill('Annie');
    await panel.locator('[name=theme]').selectOption('Midnight');
    await panel.locator('.picks input').first().uncheck();
    await save();
    assert.equal(await panel.locator('a[target=_blank],button.share').count(),0);
    assert.equal(await p.locator('.profileLinks a').count(),0);
    assert.deepEqual((await read('GET','/sites/draft')).document,draft.document);
    await shot(p,'private-desktop-en');
    await guest.goto(site+'/recipes');
    const card=guest.locator('.recipe-card').filter({hasText:/farfalle/i});
    await card.locator('app-creator-credit').waitFor();
    assert.equal(await card.locator('app-creator-credit a').count(),0);
    await card.locator('app-creator-credit').click();
    assert.equal(guest.url(),site+'/recipes');
    await card.locator('.recipe-card-link').click();
    await guest.locator('.recipe-detail-author').waitFor();
    assert.equal(await guest.locator('.recipe-detail-author a').count(),0);
    await shot(guest,'private-recipe-desktop-en');
    await guest.goto(site+'/@anna');
    await guest.locator('.public-profile-error').waitFor();
    await panel.locator('[name=isPublic]').check();
    await save();
    await guest.reload();
    await destination(guest,'anna');
    assert(!(await guest.locator('body').innerText()).includes('Private draft only'));
    await panel.locator('.unpublish').click();
    await panel.locator('.unpublish').waitFor({state:'detached'});
    await guest.reload();
    await guest.locator('.public-profile-page.theme-midnight').waitFor();
    assert.match(await guest.locator('.public-profile-page').innerText(),/Annie Lind[\s\S]*An updated biography/);
    assert.equal(await guest.locator('.public-profile-recipe app-creator-credit a').count(),2);
    assert.deepEqual((await read('GET','/sites/draft')).document,draft.document);
    await shot(guest,'unpublished-fallback-en');
    await panel.locator('.done').click();
    await p.locator('.openHistory').click();
    assert.equal(await p.locator('.editions .ordered').count(),initial.history.length);
    console.log('PASS private attribution, hidden profile, explicit visibility, unpublish and isolated draft/history');
  } finally {
    await read('PUT','/account/public-profile',restore);
    const latest=await read('GET','/sites/draft');
    if (!latest.published) await read('POST','/sites/publish',{document:original,version:latest.version});
    const {version} = await read('GET','/sites/draft');
    await read('PUT','/sites/draft',{document:initial.document,version});
  }
}

run(async browser => {
  if(!before){
    const req = await browserPage(browser);
    const kai = await session(req,'kai');
    const soup = (await kai('GET','/recipe/visibility')).find(r=>r.title==='Roast squash soup');
    if (!soup.isPublic) await kai('PUT','/recipe/visibility/'+soup.id,true);
    await req.close();
  }
  for (const mobile of [false,true]) {
    const p = await browserPage(browser,mobile,true,'kai');
    const suffix = mobile ? '-mobile-da' : '-desktop-en';
    await p.goto(site+'/recipes');
    await p.locator('article.recipe-card').first().waitFor();
    await p.locator(mobile ? 'button.menu' : '#profileDropdown').click();
    const menu = p.locator(mobile ? '#mobile-navigation .mobile-nav-links' : '[aria-labelledby=profileDropdown]');
    await menu.locator('[href="/studio"]').waitFor();
    if(!before){
      const links=await menu.locator('a').evaluateAll(nodes=>nodes.map(n=>n.getAttribute('href')));
      assert.deepEqual(links.slice(-5),['/studio','/account/recipes','/collections','/assistant','/account/settings']);
      assert(!links.includes('/account/profile'));
      assert(await menu.locator('button').last().isVisible());
    }
    await shot(p,'menu'+suffix);
    await p.locator(mobile ? 'button.menu' : '#profileDropdown').click();
    const pasta = p.locator('article.recipe-card').filter({hasText:/farfalle/i}).first();
    await pasta.waitFor();
    await shot(p,'catalogue'+suffix);
    await pasta.locator('.recipe-card-link').click();
    await p.locator('.recipe-detail-author a').waitFor();
    if(before) await p.evaluate(()=>scrollTo(0,0));
    else assert(await p.locator('.recipe-detail-author a').evaluate(el=>el.getBoundingClientRect().top>=0 && el.getBoundingClientRect().bottom<=innerHeight));
    await shot(p,'recipe'+suffix);
    if(before){
      await p.locator('.recipe-detail-author a').click();
      await p.waitForURL(/recipes\?creator=anna/);
      await p.locator('article.recipe-card').first().waitFor();
      await shot(p,'destination'+suffix);
    }
    if(!before) {
      await discover(p,mobile,suffix);
      await listView(browser,mobile);
    }
    await p.close();
    const owner = await browserPage(browser,mobile,true,'anna');
    await owner.goto(site+'/account/profile');
    if(before){
      await owner.locator('#profile-bio').waitFor();
      await shot(owner,'profile'+suffix);
      await owner.goto(site+'/studio');
      await owner.locator('.canvas .tile').first().waitFor();
      await shot(owner,'studio'+suffix);
    }
    if(!before){
      await owner.waitForURL(site+'/studio');
      await owner.locator('.canvas .tile').first().waitFor();
      assert.equal(await owner.locator('.profileLinks a').getAttribute('href'),'/@anna');
      await shot(owner,'studio'+suffix);
      await owner.locator('.openProfile').click();
      const panel=owner.locator('app-profile-settings');
      await panel.locator('.picks input').first().waitFor();
      assert.equal(await panel.locator('[name=theme]').inputValue(),'Citrus');
      assert.match(await panel.locator('[name=bio]').inputValue(),/Copenhagen/);
      assert.equal(await panel.locator('.picks :checked').count(),3);
      assert.equal(await panel.locator('app-featured-editor :checked').count(),2);
      assert(!(await panel.innerText()).includes('example.invalid'));
      await shot(owner,'profile'+suffix);
      await owner.evaluate(()=>{
        Object.defineProperty(navigator,'share',{value:undefined});
        Object.defineProperty(navigator,'clipboard',{value:{writeText:async url=>window.copied=url}});
      });
      await panel.locator('button.share').click();
      assert.equal(await owner.evaluate(()=>window.copied),site+'/@anna');
      await owner.keyboard.press('Escape');
      await panel.waitFor({state:'detached'});
    }
    await owner.close();
  }
  if(!before) await manage(browser);
}).catch(e => { console.error(e); process.exitCode = 1; });
