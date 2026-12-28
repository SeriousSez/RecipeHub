// Isolated test identities only. No routing of offer, address, pantry or preference responses.
const {chromium} = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const out = 'artifacts/DEALS1/';
const site = 'http://localhost:4200', api = 'http://localhost:55843';
const errors = [], writes = [];
(async () => {
    const browser = await chromium.launch({channel: 'chrome', headless: true});
    let page;
    const shot = async name => {
        await page.waitForTimeout(300);
        await page.screenshot({path:out+name+'.png', fullPage:true});
    };
    async function login(mobile) {
        const context = await browser.newContext({locale:'en-GB', permissions:[], isMobile:mobile, hasTouch:mobile,
            viewport:mobile ? {width:390,height:844} : {width:1440,height:1000}});
        page = await context.newPage();
        page.setDefaultTimeout(15000);
        page.on('pageerror', e => errors.push(e.message.slice(0,120)));
        page.on('request', r => {
            const url = new URL(r.url());
            if (url.origin === api && r.method() !== 'GET' && /grocery\/list|updatepantry|\/plan\//.test(url.pathname))
                writes.push(url.pathname);
        });
        await page.route('**/*', route => {
            const url = new URL(route.request().url());
            if ([site,api].includes(url.origin) || ['netdna.bootstrapcdn.com','cdn.jsdelivr.net','kit.fontawesome.com',
                'ka-f.fontawesome.com','cdn.ckeditor.com','fonts.googleapis.com','fonts.gstatic.com'].includes(url.hostname))
                return route.continue();
            return route.abort();
        });
        await page.goto(site+'/login');
        await page.locator('#identity').fill('other@example.invalid');
        await page.locator('#password').fill('Testpass1');
        await page.locator('button[type=submit]').click();
        await page.waitForURL(/\/recipes/);
        await page.locator('.guide-dismiss').click({timeout:2000}).catch(()=>{});
        const loaded = page.waitForResponse(r=>r.url()===api+'/grocery/preferences');
        await page.goto(site+'/grocery');
        await loaded;
        await page.locator('.sync-state').filter({hasText:'Saved'}).waitFor();
    }
    const lookup = async q => {
        await page.locator('.lookup input').fill(q);
        await page.locator('.lookup button').first().click();
        await page.locator('.place').first().click();
    };
    try {
        await login(false);
        await page.locator('.location-trigger').click();
        await page.locator('.lookup button').last().click();
        await page.getByText(/Location access denied/).waitFor();
        await lookup('5000');
        await page.getByRole('button',{name:'Save to account'}).click();
        await page.getByText('Shopping preferences saved.').waitFor();
        await lookup('Flakhaven 2 5000');
        await page.locator('.location-trigger').filter({hasText:/Flakhaven/}).waitFor();
        await shot('desktop-location');
        await page.getByRole('button',{name:/Use saved/}).click();
        await page.locator('.location-trigger').click();
        console.log('PASS denied geolocation, postcode, saved preference, temporary address and restore');
        for (const mobile of [false,true]) {
            if (mobile) await login(true);
            await page.locator('.location-trigger').filter({hasText:'5000'}).waitFor();
            await page.locator('.shopping-controls select').selectOption({label:'3'});
            await page.locator('.shopping-controls button').first().click();
            await page.locator('.preset').click();
            const started = Date.now();
            const results = [];
            const receive = async r => {
                if (r.url() !== api+'/grocery/nearbyoffers') return;
                assert.equal(r.status(),200);
                const result = await r.json();
                results.push(result);
                console.log('batch', Date.now()-started, result.providers);
            };
            page.on('response',receive);
            await page.locator('.generate').click();
            await page.locator('.plan-summary').waitFor({timeout:90000});
            page.off('response',receive);
            assert.ok(results.length > 0);
            console.log('week elapsed ms',Date.now()-started);
            if (!mobile) fs.writeFileSync(out+'qualification/plan-search.json',JSON.stringify({
                ...results[0], offers: results.flatMap(r=>r.offers), unmatchedIngredients:results.flatMap(r=>r.unmatchedIngredients),
                providers:results.flatMap(r=>r.providers) }));
            const prefix = mobile ? 'mobile' : 'desktop';
            console.log(prefix,await page.locator('.plan-summary,.strategy,.totals,.attention').allTextContents());
            await page.locator('.week summary').click();
            if (mobile) {
                await page.locator('.plan-summary').evaluate(e => e.scrollIntoView({block:'start'}));
                await page.screenshot({path:out+'mobile-viewport.png'});
                // Fit the whole page for the long capture so the fixed navigation stays below the data.
                await page.setViewportSize({width:390,height:await page.evaluate(()=>document.documentElement.scrollHeight)});
            }
            await shot(prefix+'-week');
            await page.locator('.week summary').click();
            await page.locator('.purchase summary').first().click();
            await page.locator('.planner').screenshot({path:out+prefix+'-basket.png'});
            await page.locator('.strategy').last().click();
            assert.equal(await page.locator('.strategy').last().getAttribute('aria-pressed'),'true');
            assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth));
            assert.equal(await page.locator('.week div').count(),7);
            assert.equal(await page.locator('.planner .attention').count(),0);
            console.log('PASS',prefix,process.env.CATALOG_REPLAY ? 'replayed' : 'live', 'plan, complete three-stop budget, seven days, no page overflow');
        }
        assert.deepEqual(errors,[]);
        assert.deepEqual(writes,[]);
        console.log('PASS fresh account readback, no plan, pantry or grocery writes');
        // Explicitly add one test recipe to the disposable identity for the list view.
        if (!await page.locator('tr.clickable').filter({hasText:'Chicken breast'}).count()) {
            await page.locator('.grocery-hero-actions .btn-brand-alt').click();
            await page.locator('.recipe-selection-card').filter({hasText:'Lemon Chicken'}).click();
        }
        await page.locator('tr.clickable').filter({hasText:'Chicken breast'}).waitFor();
        await page.locator('.sync-state').filter({hasText:'Saved'}).waitFor();
        for (const mobile of [true,false]) {
            if (!mobile) await login(false);
            await page.locator('[data-guide-target=grocery-offers]').click();
            const panel = page.locator('#grocery-deals-results');
            await panel.locator('.purchase').first().waitFor({timeout:60000});
            await panel.locator('.grocery-offer-group-heading').filter({hasText:/Chicken breast/i}).locator('button[aria-expanded]').last().click();
            await panel.locator('.grocery-offer-item').first().waitFor();
            assert.ok(await panel.locator('.grocery-offer-refine').evaluateAll(nodes =>
                nodes.every(node=>node.scrollWidth <= node.clientWidth + 1)));
            await page.waitForTimeout(600);
            if (mobile) await page.setViewportSize({width:390,height:await page.evaluate(()=>document.documentElement.scrollHeight)});
            await page.locator('.grocery-offers-panel:not(.shopping-tools)').screenshot({path:out+(mobile?'mobile':'desktop')+'-offers.png'});
            assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth));
        }
        assert.deepEqual(errors,[]);
        console.log('PASS local test recipe with',process.env.CATALOG_REPLAY ? 'replayed' : 'live','nearby offers and no horizontal overflow');
    } catch (e) {
        console.error(e.message.slice(0,500),errors,e.stack?.split('\n').filter(l=>l.includes('browser.cjs')).slice(-3));
        if(page) await shot('browser-debug');
        process.exitCode = 1;
    } finally { await browser.close(); }
})().catch(e=>{ console.error(e.message); process.exitCode=1; });
