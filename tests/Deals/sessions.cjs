// Temporary test profile. Advance the client clock without changing the host or server.
const {chromium} = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const out = 'artifacts/session/';
const site = 'http://localhost:4200', api = 'http://localhost:55843';
(async()=>{
    fs.mkdirSync(out,{recursive:true});
    const browser = await chromium.launch({channel:'chrome',headless:true});
    const context = await browser.newContext({locale:'en-GB',isMobile:true,hasTouch:true,viewport:{width:390,height:844}});
    const page = await context.newPage();
    page.setDefaultTimeout(15000);
    const errors=[], sent=[];
    page.on('pageerror',e=>errors.push(e.message.slice(0,100)));
    page.on('request',r=>{ if (r.url()===api+'/grocery/list/changes') sent.push(r.postDataJSON().operationId); });
    await page.route('**/*',r=>[site,api].includes(new URL(r.request().url()).origin) ||
        ['netdna.bootstrapcdn.com','cdn.jsdelivr.net','kit.fontawesome.com','ka-f.fontawesome.com','fonts.googleapis.com','fonts.gstatic.com']
            .includes(new URL(r.request().url()).hostname) ? r.continue() : r.abort());
    const login = async account=>{
        await page.goto(site+'/login');
        await page.locator('#identity').fill(account+'@example.invalid');
        await page.locator('#password').fill('Testpass1');
        await page.locator('button[type=submit]').click();
        await page.waitForURL(/\/recipes/);
        await page.locator('.guide-dismiss').click({timeout:1500}).catch(()=>{});
        await page.goto(site+'/grocery');
        await page.locator('.sync-state').filter({hasText:'Saved'}).waitFor();
    };
    const item = page.locator('tr.clickable').filter({hasText:'Private lentils'});
    try {
        await login('expired');
        const owner = await page.evaluate(()=>localStorage.getItem('userId'));
        const cache = ()=>page.evaluate(id=>JSON.parse(localStorage.getItem('recipehub-grocery-v3:'+id)),owner);
        await context.setOffline(true);
        await page.locator('.sync-state').filter({hasText:'Offline'}).waitFor();
        await page.locator('.grocery-hero-actions .btn-brand-secondary').first().click();
        const picker = page.locator('[name=groceryIngredientName]');
        await picker.locator('input').fill('Private lentils');
        await picker.locator('.taxonomy-add').click();
        await page.locator('#grocery-ingredient-amount').fill('3');
        await page.locator('.grocery-add-submit').click();
        await item.waitFor();
        const pending = (await cache()).queue;
        assert.equal(pending.length,1);
        assert.ok(!JSON.stringify(pending).includes('Bearer'));
        await page.clock.setFixedTime(new Date(Date.now()+32*86400000));
        await page.evaluate(()=>window.dispatchEvent(new Event('focus')));
        await page.locator('a.alert-warning[href="/login"]').waitFor();
        await item.waitFor({state:'hidden'});
        await page.screenshot({path:out+'expired.png'});
        await context.setOffline(false);
        await page.clock.setFixedTime(new Date());
        await login('other');
        assert.equal(await item.count(),0);
        assert.deepEqual((await cache()).queue,pending);
        assert.deepEqual(sent,[]);
        console.log('PASS expiry offline, private pending record, no guest or other-account replay on reconnect');
        await login('expired');
        await item.waitFor();
        assert.equal((await cache()).queue.length,0);
        assert.deepEqual(sent,[pending[0].change.operationId]);
        assert.equal(await item.count(),1);
        await page.screenshot({path:out+'resumed.png'});
        console.log('PASS fresh same-owner login resumes original operation once');
        for (const [url,selector] of [['account/settings','app-settings'],['account/profile','app-profile'],['recipes/create','app-create']]) {
            await page.goto(site+'/'+url);
            await page.locator(selector).waitFor({state:'attached'});
        }
        await page.goto(site+'/dashboard');
        await page.waitForURL(/\/login\?returnUrl=/);
        assert.deepEqual(errors,[]);
        console.log('PASS lazy account and recipe routes and denial of dashboard to a regular account');
    } catch (e) {
        console.error(e.message.slice(0,400),errors,e.stack?.split('\n').slice(-2));
        await page.screenshot({path:out+'debug.png'});
        process.exitCode=1;
    } finally { await browser.close(); }
})();