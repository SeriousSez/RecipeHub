// Run against run.ps1 -Serve and the Angular development build, in fresh temporary Chrome contexts only.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const out = process.env.DEALS_CHECK ? 'artifacts/DEALS1/regression/' : 'artifacts/GROCERY-SYNC1/';
const site = 'http://localhost:4200', api = 'http://localhost:55843';
const network = [], errors = [], pages = {};
const weekly = { 'Chicken breast':750, 'Dry bulgur':360, 'Canned chickpeas':360, 'Frozen mixed vegetables':600,
    Potatoes:1500, Eggs:12, 'Cottage cheese':900, 'Frozen chopped spinach':450, 'Lean minced beef':200,
    'Kidney beans':240, 'Chopped tomatoes':400, 'Brown rice':120 };
const legacy = Array.from({length:31},(_,i)=>({name:i===0?'Breakfast oats':i===1?'Snack almonds':'Manual '+(i+1),
    amount:i+0.25, amountType:'Gram',created:'2026-12-28',description:'',image:null}));
const shot = async (p,name) => {
    await p.waitForTimeout(300);
    await p.screenshot({path:out+name+'.png',fullPage:true});
};
const state = p => p.evaluate(()=>JSON.parse(localStorage.getItem('recipehub-grocery-v3:'+localStorage.getItem('userId'))));
async function saved(p) {
    await p.locator('.sync-state').filter({hasText:/^(Saved|Gemt)$/}).waitFor();
    assert.equal((await state(p)).queue.length,0);
}
const row = (p,name)=>p.locator('tr.clickable').filter({hasText:name}).first();
async function compare(p, expected) {
    await saved(p);
    const rows = await p.locator('tr.clickable').evaluateAll(rows=>rows.map(r=>Array.from(r.querySelectorAll('td'),x=>x.textContent.trim())));
    assert.deepEqual(Object.fromEntries(rows.map(([name,amount])=>[name,parseFloat(amount.replaceAll(',',''))])),expected);
    assert.equal(rows.length,Object.keys(expected).length);
}
async function refresh(p) {
    const response = p.waitForResponse(r=>r.url()===api+'/grocery/list');
    await p.locator('.sync-refresh').click();
    await response;
    await saved(p);
}
async function add(p,name,n,online=true) {
    await p.locator('.grocery-hero-actions .btn-brand-secondary').first().click();
    const picker = p.locator('[name=groceryIngredientName]');
    await picker.locator('input').fill(name);
    await picker.locator('.taxonomy-add').click();
    await p.locator('#grocery-ingredient-amount').fill(String(n));
    await p.locator('.grocery-add-submit').click();
    await row(p,name).waitFor();
    if(online) await saved(p);
}
async function edit(p,name,n,online=true) {
    await p.locator('.grocery-view-tab').nth(1).click();
    await row(p,name).locator('.grocery-row-action button').first().click();
    await p.locator('.grocery-edit-amount input[type=number]').fill(String(n));
    if (name==='Oranges') {
        assert.ok(await p.locator('.editing').evaluate(el=>{
            const input=el.querySelector('input[type=number]').getBoundingClientRect();
            const save=el.querySelector('.is-save').getBoundingClientRect();
            return input.width>60 && input.right<save.left && save.right<=innerWidth && document.documentElement.scrollWidth===innerWidth;
        }));
        await shot(p,'mobile-edit-form');
    }
    await p.locator('.is-save').click();
    await p.locator('.grocery-view-tab').first().click();
    if(online) await saved(p);
}
async function week(p) {
    await p.goto(site+'/food-plan');
    await p.locator('.food-plan-entry').nth(13).waitFor();
    const done = p.waitForResponse(r=>r.url()===api+'/grocery/list/changes');
    await p.locator('.food-plan-grocery-button').click();
    assert.equal((await done).status(),200);
    await p.waitForFunction(()=>JSON.parse(localStorage.getItem('recipehub-grocery-v3:'+localStorage.getItem('userId'))).queue.length===0);
    await shot(p,'plan');
    await p.goto(site+'/grocery');
    await saved(p);
}
(async()=>{
fs.mkdirSync(out,{recursive:true});
const browser = await chromium.launch({channel:'chrome',headless:true});
async function login(label, account='local', mobile=false, da=false) {
    const context = await browser.newContext({locale:da?'da-DK':'en-GB', viewport:mobile?{width:390,height:844}:{width:1440,height:1000},
        isMobile:mobile, hasTouch:mobile, acceptDownloads:true, permissions:['geolocation'], geolocation:{latitude:55.67,longitude:12.55}});
    const p = pages[label] = await context.newPage();
    p.setDefaultTimeout(10000);
    p.on('pageerror',e=>errors.push([label,e.message.slice(0,180)]));
    p.on('response',async r=>{
        const url = new URL(r.url());
        if (url.origin !== api) return;
        const event = {label,path:url.pathname,method:r.request().method(),status:r.status(),
            conditional:!!(r.request().headers()['if-match']||r.request().headers()['if-none-match']),
            fixture:url.pathname==='/grocery/nearbyoffers',
            cors:r.headers()['access-control-allow-origin']};
        network.push(event);
        if (event.path.startsWith('/grocery/list') && event.status===200) {
            const data = await r.json().catch(()=>({}));
            event.version = data.version ?? data.server?.version;
            event.contributions = data.items?.length ?? data.server?.items?.length;
            event.kind = r.request().postDataJSON()?.kind;
        }
    });
    await p.route('**/*',r=>{
        const url = new URL(r.request().url());
        if (url.origin===api && url.pathname==='/grocery/nearbyoffers')
            return r.fulfill({headers:{'Access-Control-Allow-Origin':site},json:{stores:[],unmatchedIngredients:[],
                offers:[{ingredientName:'Chicken breast',productName:'Demo chicken 500 g',price:40,currency:'DKK'}]}});
        if ([site,api].includes(url.origin) || ['netdna.bootstrapcdn.com','cdn.jsdelivr.net','kit.fontawesome.com',
            'ka-f.fontawesome.com','cdn.ckeditor.com','fonts.googleapis.com','fonts.gstatic.com'].includes(url.hostname))
            return r.continue();
        return r.abort();
    });
    await p.goto(site+'/login');
    await p.locator('#identity').fill(account+'@example.invalid');
    await p.locator('#password').fill('Testpass1');
    await p.locator('button[type=submit]').click();
    await p.waitForURL(/\/recipes/);
    await p.locator('.guide-dismiss').click({timeout:2000}).catch(()=>{});
    await p.goto(site+'/grocery');
    await saved(p);
    return p;
}
try {
    const d = await login('desktop');
    await compare(d,{});
    await add(d,'Oranges',2);
    await compare(d,{Oranges:2});
    await shot(d,'desktop-created');
    const m = await login('mobile','local',true);
    await compare(m,{Oranges:2});
    await shot(m,'mobile-open');
    await edit(m,'Oranges',3.5);
    await compare(m,{Oranges:3.5});
    await shot(m,'mobile-edited');
    const focusRead = d.waitForResponse(r=>r.url()===api+'/grocery/list');
    await d.evaluate(()=>window.dispatchEvent(new Event('focus')));
    await focusRead;
    await compare(d,{Oranges:3.5});
    await shot(d,'desktop-edited');
    console.log('PASS desktop create, fresh mobile login, mobile edit and desktop refresh');
    await week(d);
    const planned = {...weekly, Oranges:3.5};
    await compare(d,planned);
    await refresh(m);
    await compare(m,planned);
    assert.equal((await state(d)).snapshot.items.find(i=>i.name==='Eggs').occurrences.length,6);
    await add(d,'Breakfast fruit',2);
    await add(d,'Snack crackers',4);
    await week(d);
    const manual = {...planned, 'Breakfast fruit':2, 'Snack crackers':4};
    await compare(d,manual);
    await refresh(m);
    await compare(m,manual);
    await shot(d,'desktop-week');
    await shot(m,'mobile-week');
    console.log('PASS 14 servings, 12 weekly quantities, reimport preserves manual breakfast and snack rows on both devices');
    await m.context().setOffline(true);
    await m.locator('.sync-state').filter({hasText:'Offline'}).waitFor();
    await add(m,'Apples',5,false);
    await edit(m,'Breakfast fruit',6,false);
    await row(m,'Oranges').locator('.grocery-row-action button').click();
    assert.equal((await state(m)).queue.length,3);
    await shot(m,'offline-mobile');
    await add(d,'Coffee',1);
    await m.context().setOffline(false);
    const updated = {...weekly, 'Breakfast fruit':6, 'Snack crackers':4, Apples:5, Coffee:1};
    await compare(m,updated);
    await refresh(d);
    await compare(d,updated);
    await shot(d,'desktop-reconnected');
    console.log('PASS offline add, edit and delete replay after disjoint desktop change');
    await m.context().setOffline(true);
    await edit(m,'Coffee',2,false);
    await edit(d,'Coffee',3);
    await m.context().setOffline(false);
    await m.locator('.conflict').waitFor();
    await shot(m,'mobile-conflict');
    await m.locator('.conflict button').first().click();
    updated.Coffee = 3;
    await compare(m,updated);
    console.log('PASS overlapping edit requires explicit choice');
    let lost = false;
    await m.route('**/grocery/list/changes',async route=>{
        if (!lost && route.request().postDataJSON()?.kind==='transfer') {
            const committed = await route.fetch();
            assert.equal(committed.status(),200);
            const receipt = await committed.json();
            network.push({label:'mobile',path:'/grocery/list/changes',kind:'transfer',status:200,version:receipt.version,
                conditional:!!route.request().headers()['if-match'], acknowledgement:'deliberately dropped after commit'});
            lost=true;
            return route.abort('failed');
        }
        return route.continue();
    });
    for(const name of ['Apples','Eggs']) await row(m,name).locator('input[type=checkbox]').check();
    await m.locator('.grocery-list-actions button').nth(1).click();
    await row(m,'Apples').waitFor({state:'hidden'});
    assert.ok(lost);
    delete updated.Apples;
    delete updated.Eggs;
    await compare(m,updated);
    await refresh(d);
    await compare(d,updated);
    for(const [p,label] of [[d,'desktop'],[m,'mobile']]) {
        await p.goto(site+'/pantry');
        await p.locator('.pantry-table tbody tr').nth(1).waitFor();
        const stock = await p.locator('.pantry-table tbody tr').evaluateAll(rows=>rows.map(r=>[r.querySelector('input[type=text]').value,Number(r.querySelector('input[type=number]').value)]));
        assert.deepEqual(stock,[['Apples',5],['Eggs',12]]);
        await shot(p,label+'-pantry');
    }
    console.log('PASS dropped transfer acknowledgement, two purchases deposited exactly once and removed on both devices');
    const l = await login('migration','legacy',false,true);
    await l.evaluate(rows=>localStorage.setItem('recipehub-grocery-ingredients',JSON.stringify(rows)),legacy);
    await l.reload();
    await saved(l);
    await shot(l,'legacy-before-da');
    const file = l.waitForEvent('download');
    await l.locator('.backup').click();
    const backup = JSON.parse(fs.readFileSync(await (await file).path(),'utf8'));
    assert.deepEqual(JSON.parse(backup.raw),legacy);
    assert.equal(await l.locator('.preview').isEnabled(),false);
    await l.locator('.legacy-review input[type=checkbox]').check();
    await l.locator('.preview').click();
    await l.locator('.confirm-import').waitFor();
    assert.equal(await l.locator('.review-line').count(),31);
    assert.equal(await l.locator('tr.clickable').count(),0);
    await shot(l,'legacy-preview-da');
    await l.locator('.legacy-review details summary').click();
    assert.equal(await l.locator('.legacy-review details div').count(),31);
    await l.locator('.legacy-review details summary').click();
    await l.locator('.confirm-import').click();
    await l.locator('tr.clickable').nth(30).waitFor();
    await saved(l);
    assert.equal((await state(l)).verified.length,1);
    assert.deepEqual(await l.evaluate(()=>JSON.parse(localStorage.getItem('recipehub-grocery-ingredients'))),legacy);
    await shot(l,'legacy-verified-da');
    await l.reload();
    await saved(l);
    await l.locator('.backup').click();
    await l.locator('.legacy-review input[type=checkbox]').check();
    await l.locator('.preview').click();
    await l.locator('.migration-state').filter({hasText:/allerede|already/}).waitFor();
    assert.equal(await l.locator('.confirm-import').count(),0);
    const fresh = await login('fresh','legacy',true);
    await compare(fresh,Object.fromEntries(legacy.map(i=>[i.name,i.amount])));
    assert.deepEqual((await state(fresh)).snapshot.items.map(i=>[i.name,i.amount,i.amountType]),legacy.map(i=>[i.name,i.amount,i.amountType]));
    await shot(fresh,'legacy-fresh');
    const second = await login('different','second');
    await compare(second,{});
    await shot(second,'different-account');
    await second.locator('.grocery-hero-actions .btn-brand-alt').click();
    await second.locator('.recipe-selection-card').filter({hasText:'Lemon Chicken'}).click();
    await row(second,'Chicken breast').waitFor();
    await saved(second);
    await compare(second,{'Chicken breast':500,'Dry bulgur':240,'Canned chickpeas':240,'Frozen mixed vegetables':400});
    assert.ok((await state(second)).snapshot.items.every(i=>i.source==='recipe' && i.sourceRecipeId && i.id));
    await second.locator('.grocery-view-tab').nth(2).click();
    await second.locator('.grocery-group-header').first().waitFor();
    await second.locator('[data-guide-target=grocery-offers]').click();
    await second.locator('.grocery-offer-item').getByText('Demo chicken 500 g').first().waitFor();
    await shot(second,'direct-recipe-deals-fixture');
    console.log('PASS direct recipe, category groups and controlled nearby offer');
    await second.evaluate(()=>{
        const key = 'recipehub-grocery-v2:'+localStorage.getItem('userId');
        const items = [{name:'Chicken breast',amount:.25,amountType:'Kilogram'},
            {name:'Chicken breast',amount:2,amountType:'Piece'}, {name:'Snack fruit',amount:1,amountType:'Piece'}];
        localStorage.setItem(key,JSON.stringify({ingredients:items,recipes:[],migrated:true}));
        localStorage.setItem('recipehub-grocery-ingredients',JSON.stringify(items));
    });
    await second.reload();
    await saved(second);
    assert.equal(await second.locator('.backup').count(),1);
    await second.locator('.backup').click();
    await second.locator('.legacy-review input[type=checkbox]').check();
    await second.locator('.preview').click();
    await second.locator('.confirm-import').waitFor();
    assert.equal(await second.locator('.overlap').count(),2);
    assert.equal(await second.locator('.confirm-import').isEnabled(),false);
    await shot(second,'legacy-overlap-en');
    await second.locator('.overlap select').first().selectOption('add');
    await second.locator('.overlap select').last().selectOption('skip');
    await second.locator('.legacy-review details summary').click();
    await second.locator('.legacy-review details').getByText(/750 g/).waitFor();
    assert.equal(await second.locator('.confirm-import').isEnabled(),true);
    await shot(second,'legacy-totals-en');
    console.log('PASS v2 takes precedence, unit overlaps require choices and 250 g plus 500 g previews as 750 g');
    assert.deepEqual(errors,[]);
    console.log('PASS Danish explicit backup, 31 exact FIX1 rows, duplicate prevention, fresh English mobile profile and different account isolation');
} catch(e) {
    console.error(e.message.slice(0,800),e.stack?.split('\n').filter(x=>x.includes('browser.cjs')).slice(-3),errors,network.slice(-4));
    for (const [label,p] of Object.entries(pages)) {
        console.log(label,p.url().split('?')[0],(await p.locator('.sync-strip, .alert, .migration-state').allTextContents()).join(' ').slice(0,200));
        await shot(p,'debug-'+label);
    }
    process.exitCode = 1;
} finally {
    fs.writeFileSync(out+'network.json',JSON.stringify({network,errors},null,2));
    await browser.close();
}
})().catch(err=>{console.error(err.message);process.exitCode=1});
