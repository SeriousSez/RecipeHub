// Run only with the disposable GroceryChecks host and fresh Chrome profiles.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const out = 'artifacts/INTEGRATION1/';
const api = 'http://localhost:55843', site = 'http://localhost:4200';
fs.mkdirSync(out, {recursive:true});
const errors = [], metrics = [];
const saved = p => p.locator('.sync-state').filter({hasText:/^(Saved|Gemt)$/}).waitFor();
const rows = p => p.evaluate(()=>JSON.parse(localStorage.getItem('recipehub-grocery-v3:'+localStorage.getItem('userId'))).snapshot.items
    .map(i=>[i.name,i.amount,i.amountType]).sort());
const fit = async p => assert.ok(await p.evaluate(()=>document.documentElement.scrollWidth <= innerWidth));
async function login(p, account) {
    await p.goto(site+'/login');
    await p.locator('#identity').fill(account+'@example.invalid');
    await p.locator('#password').fill('Testpass1');
    await p.locator('button[type=submit]').click();
    await p.waitForURL(/\/recipes/);
    await p.locator('.guide-dismiss').click({timeout:1500}).catch(()=>{});
    await p.goto(site+'/grocery');
    await saved(p);
}
async function generate(p) {
    await p.locator('.location-trigger').filter({hasText:/5000/}).waitFor();
    if (!await p.locator('.generate').count()) await p.locator('.shopping-controls button').first().click();
    if (!await p.locator('.preset').isVisible()) await p.locator('.planner details summary').first().click();
    await p.locator('.preset').click();
    await p.locator('.generate').click();
    await p.locator('.plan-summary').waitFor({timeout:100000});
    await p.locator('.week summary').click();
    await fit(p);
}
(async()=>{
    const browser = await chromium.launch({channel:'chrome',headless:true});
    let current;
    async function device(mobile=false) {
        const c = await browser.newContext({locale:mobile?'da-DK':'en-GB',permissions:[],isMobile:mobile,
            hasTouch:mobile,viewport:mobile?{width:390,height:844}:{width:1440,height:1000}});
        const p = current = await c.newPage();
        p.setDefaultTimeout(16000);
        p.on('pageerror',e=> errors.push(e.message.slice(0,100)));
        p.on('response', async r=>{
            if (!r.url().startsWith(api)) return;
            metrics.push({path:new URL(r.url()).pathname,status:r.status(),bytes:(await r.body().catch(()=>[])).length});
        });
        await p.route('**/*',r=>[site,api].includes(new URL(r.request().url()).origin) ||
            ['netdna.bootstrapcdn.com','cdn.jsdelivr.net','kit.fontawesome.com','ka-f.fontawesome.com','fonts.googleapis.com','fonts.gstatic.com']
                .includes(new URL(r.request().url()).hostname) ? r.continue() : r.abort());
        await p.addInitScript(()=> {
            window.gpsCalls = 0;
            navigator.geolocation.getCurrentPosition = () => { window.gpsCalls++; throw Error('GPS not permitted'); };
        });
        return p;
    }
    try {
        const d = await device();
        await login(d,'variety');
        if (!await d.locator('.location-trigger').filter({hasText:/5000/}).count()) {
            await d.locator('.location-trigger').click();
            await d.locator('.lookup input').fill('5000');
            await d.locator('.lookup button').first().click();
            await d.locator('.place').first().click();
            await d.getByRole('button',{name:'Save to account'}).click();
            await d.getByText('Shopping preferences saved.').waitFor();
            await d.locator('.location-trigger').click();
        }
        const m = await device(true);
        await login(m,'variety');
        await m.locator('.location-trigger').filter({hasText:/5000/}).waitFor();
        current=d;
        await generate(d);
        const preview = d.waitForResponse(r=>r.url()===api+'/foodplan/week/preview');
        await d.locator('.inspect').click();
        const response = await preview;
        assert.equal(response.status(),200);
        const diff = await response.json(), proposal = response.request().postDataJSON();
        const totals = proposal.days.map(ms=>ms.reduce(([e,p],m)=>[e+m.kcal,p+m.protein],[0,0]));
        assert.equal(proposal.days.length,7);
        assert.equal(new Set(proposal.days.flatMap(ms=>ms.slice(1,3).map(m=>m.title))).size,4);
        assert.equal(new Set(proposal.days.map(ms=>ms.map(m=>m.title).join(','))).size,7);
        assert.ok(totals.every(([e,p])=>e>=1800 && e<=2000 && p>=120 && p<=140));
        assert.ok(!/fish|pork|salmon|bacon/i.test(JSON.stringify(proposal.days)));
        assert.ok(proposal.days.flat().some(m=>m.batch));
        assert.ok(!diff.blocked);
        const expected = diff.needs.map(i=>[i.name,i.amount,i.amountType]).sort();
        assert.equal((await rows(m)).length,0);
        const menu = proposal.days.map((ms,i)=>({day:i+1,meals:ms.map(m=>m.title),kcal:Math.round(totals[i][0]),protein:+totals[i][1].toFixed(1)}));
        const strategy = await d.locator('.strategy').allTextContents();
        assert.match(strategy[1],/12\/12/);
        assert.ok(parseFloat((await d.locator('.strategy strong').nth(1).textContent()).trim())<=460);
        fs.writeFileSync(out+'week.json',JSON.stringify({start:proposal.start,menu,expected,strategy},null,2));
        console.log('PASS saved Odense, review, seven varied days, individual targets, no preview writes',strategy);
        await d.locator('.meals details').first().locator('summary').click();
        await d.locator('.planner').screenshot({path:out+'desktop-review.png'});
        let repeated = false;
        await d.route('**/foodplan/week/confirm',async r=>{
            const first = await r.fetch(), second = await r.fetch();
            assert.equal(first.status(),200);
            assert.equal(second.status(),200);
            assert.equal((await second.json()).replay,true);
            repeated=true;
            await r.abort('failed');
        });
        await d.locator('.confirm-week').click();
        await d.locator('.check-save').waitFor();
        assert.ok(repeated);
        await d.reload();
        await saved(d);
        await d.locator('.shopping-controls button').first().click();
        await d.locator('.check-save').click();
        await d.locator('.save-state').filter({hasText:'Meals saved'}).waitFor();
        await d.locator('.planner').screenshot({path:out+'recovered.png'});
        assert.deepEqual(await rows(d),expected);
        current=m;
        await m.locator('.sync-refresh').click();
        await m.locator('tr.clickable').nth(expected.length-1).waitFor();
        assert.deepEqual(await rows(m),expected);
        await m.screenshot({path:out+'mobile-synced.png',fullPage:true});
        console.log('PASS double submit, lost acknowledgements, reload, durable receipt, exact second-device quantities');
        const read = m.waitForResponse(r=>r.url().startsWith(api+'/foodplan?'));
        await m.goto(site+'/food-plan');
        const meals = await (await read).json();
        assert.equal(meals.length,28);
        for (const slot of ['Breakfast','Lunch','Dinner','Snack'])
            assert.equal(meals.filter(x=>x.privateMeal && x.mealSlot===slot && x.recipe.ingredients.length).length,7);
        await m.locator('.food-plan-entry').nth(27).waitFor();
        await m.locator('.food-plan-entry').first().click();
        await fit(m);
        await m.screenshot({path:out+'mobile-plan-da.png',fullPage:true});
        await m.goto(site+'/grocery');
        await saved(m);
        const oats = m.locator('tr.clickable').filter({hasText:/Oats|Havregryn/i}).first();
        await oats.locator('input[type=checkbox]').check();
        await m.locator('.grocery-list-actions button').nth(1).click();
        await oats.waitFor({state:'hidden'});
        await saved(m);
        await generate(m);
        const stock = await m.locator('.stock').allTextContents();
        assert.ok(stock.some(s=>s.includes('Oats')));
        assert.equal(await m.evaluate(()=>window.gpsCalls),0);
        assert.equal(await d.evaluate(()=>window.gpsCalls),0);
        assert.ok(await m.locator('.planner').getByText(/Gem denne periode/).count());
        await m.locator('.week').scrollIntoViewIfNeeded();
        await m.screenshot({path:out+'mobile-viewport-da.png'});
        await m.setViewportSize({width:390,height:await m.evaluate(()=>document.documentElement.scrollHeight)});
        await m.locator('.planner').screenshot({path:out+'mobile-review-da.png'});
        console.log('PASS 28 private meals, Danish mobile plan, transactional transfer and new pantry deduction',stock);
        assert.deepEqual(errors,[]);
    } catch(e) {
        console.error(e.message.slice(0,350),e.stack?.split('\n').slice(-2),errors,metrics.slice(-5));
        if (current) await current.screenshot({path:out+'debug.png',fullPage:true});
        process.exitCode=1;
    } finally {
        fs.writeFileSync(out+'requests.json',JSON.stringify(metrics,null,2));
        await browser.close();
    }
})();