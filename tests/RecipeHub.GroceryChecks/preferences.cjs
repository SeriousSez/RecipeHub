// run.ps1 -Net10 -Preferences. Use Chrome with playwright-core available on NODE_PATH.
// Intercept the production bundle's API origin before any login. The test only contacts loopback and static CDNs.
const { chromium } = require('playwright-core');
const fs = require('node:fs'),
    path = require('node:path'),
    assert = require('node:assert/strict');
const site = 'http://localhost:4200',
    api = 'http://127.0.0.1:55847';
const root = path.resolve(__dirname, '../../RecipeHub/dist/RecipeHub/browser');
const out = path.resolve(__dirname, '../../artifacts/assistant-r1');
const wanted = {
    adults: 1,
    budget: 460,
    kcalMin: 1400,
    kcalMax: 1800,
    proteinMin: 120,
    proteinMax: 140,
    minutes: 30,
    distinct: 4,
    sessions: 3,
    visits: 2,
    avoid: ['pork', 'fish'],
    usePantry: true,
    useCampaigns: true,
    economy: true,
    batch: true,
    freezer: true,
    repeatBreakfast: false,
    repeatSnack: false,
    weekly: true,
    language: 'da',
    notify: true
};
let browser, p;
const shot = async (n) => {
    await p.evaluate(() => scrollTo(0, document.documentElement.scrollHeight));
    await p.waitForTimeout(300);
    await p.screenshot({ path: path.join(out, n + '.png'), fullPage: true });
};
async function login(account) {
    await p.goto(site + '/login');
    await p.locator('#identity').fill(account + '@example.invalid');
    await p.locator('#password').fill('Testpass1');
    await p.locator('button[type=submit]').click();
    await p.waitForURL(/\/recipes/);
    await p
        .locator('.guide-dismiss')
        .click({ timeout: 1200 })
        .catch(() => {});
}
async function open(account, da = false, m = false) {
    const ctx = await browser.newContext({
        locale: da ? 'da-DK' : 'en-GB',
        viewport: m ? { width: 390, height: 844 } : { width: 1440, height: 1000 },
        isMobile: m,
        hasTouch: m,
        permissions: ['geolocation'],
        geolocation: { latitude: 55.396, longitude: 10.389 },
        serviceWorkers: 'block'
    });
    p = await ctx.newPage();
    p.setDefaultTimeout(25000);
    p.on('pageerror', (e) => console.log('Page error', e.message));
    p.on('response', (r) => {
        if (r.status() >= 400 && r.url().includes('sezginsahin.dk'))
            console.log(r.request().method(), new URL(r.url()).pathname, r.status());
    });
    await ctx.route('**/*', async (r) => {
        const req = r.request(),
            u = new URL(req.url());
        if (u.origin === site) {
            const rel = u.pathname.includes('.') ? u.pathname.substring(1) : 'index.html';
            const file = path.resolve(root, rel);
            if (!file.startsWith(root + path.sep) || !fs.existsSync(file)) return r.abort();
            return r.fulfill({ path: file });
        }
        if (u.origin === 'https://recipes.api.sezginsahin.dk') {
            if (u.pathname.match(/nearbyoffers|locations/)) throw Error('Unexpected provider request');
            const resp = await r.fetch({ url: api + u.pathname + u.search, maxRedirects: 0 });
            return r.fulfill({
                response: resp,
                headers: {
                    ...resp.headers(),
                    'access-control-allow-origin': site,
                    'access-control-allow-credentials': 'true',
                    'access-control-expose-headers': 'ETag'
                }
            });
        }
        if (
            [
                'netdna.bootstrapcdn.com',
                'cdn.jsdelivr.net',
                'kit.fontawesome.com',
                'ka-f.fontawesome.com',
                'cdn.ckeditor.com',
                'fonts.googleapis.com',
                'fonts.gstatic.com'
            ].includes(u.hostname)
        )
            return r.continue();
        return r.abort();
    });
    await login(account);
}
const stage = process.argv[2] || 'setup';
const menu = (m) => p.locator(m ? 'button.menu' : '#profileDropdown');
const items = (m) => p.locator(m ? '#mobile-navigation .mobile-nav-links' : '[aria-labelledby=profileDropdown]');
async function headers() {
    return { authorization: 'Bearer ' + (await p.evaluate(() => localStorage.getItem('authToken'))) };
}
const status = async () => (await p.request.get(api + '/assistant', { headers: await headers() })).json();
const save = async (expected) => {
    const response = p.waitForResponse((r) => r.url().endsWith('/assistant/preferences'));
    await p.locator('.save-bar button').click();
    const res = await response;
    assert.deepEqual(res.request().postDataJSON(), expected);
    assert.equal(res.status(), 200);
    const s = await res.json();
    assert.deepEqual(s.preferences, expected);
    assert.equal(s.nextProposalUtc, expected.weekly ? '2027-01-03T08:00:00Z' : null);
    await p.locator('.save-bar strong').waitFor();
    assert.equal(await p.locator('.save-bar .attention').count(), 0);
};
async function checkForm(target) {
    await p.locator('.preferences').waitFor();
    for (const key of [
        'adults',
        'budget',
        'kcalMin',
        'kcalMax',
        'proteinMin',
        'proteinMax',
        'minutes',
        'distinct',
        'sessions',
        'visits'
    ])
        assert.equal(await p.locator('.fields input[name=' + key + ']').inputValue(), String(target[key]));
    assert.equal(await p.locator('.avoid input').inputValue(), target.avoid.join(', '));
    const flags = await p.locator('.choices input').evaluateAll((a) => a.map((el) => el.checked));
    assert.deepEqual(flags, [true, true, true, true, true, false, false]);
    assert.equal(await p.locator('.weekly input').isChecked(), target.weekly);
    if (target.weekly) {
        assert.equal(await p.locator('.notify input').isChecked(), target.notify);
        assert.ok(await p.locator('input[value=' + target.language + ']').isChecked());
    }
    assert.deepEqual((await status()).preferences, target);
}
async function navigation(m, lang) {
    const suffix = (m ? 'mobile-' : 'desktop-') + lang;
    await p.goto(site + '/food-plan');
    await p.locator('.assistant-shortcut').waitFor();
    assert.equal(await p.locator('html').getAttribute('lang'), lang);
    await p.waitForTimeout(300);
    assert.equal(await p.evaluate(() => document.documentElement.scrollWidth > innerWidth), false);
    await p.screenshot({ path: path.join(out, 'food-' + suffix + '.png') });
    await p.locator('.assistant-shortcut').click();
    await p.locator('.overview').waitFor();
    await menu(m).click();

    for (const route of ['/assistant', '/studio', '/account/recipes', '/account/settings', '/collections'])
        assert.ok(
            await items(m)
                .locator('a[href="' + route + '"]')
                .isVisible(),
            route
        );
    const assistant = items(m).locator('[href="/assistant"]');
    const icon = assistant.locator('i');
    if (m)
        assert.ok(
            await p
                .locator('.save-bar')
                .evaluate(
                    (el) =>
                        el.getBoundingClientRect().bottom <=
                        document.querySelector('app-mobile-footer footer').getBoundingClientRect().top
                )
        );
    await p.evaluate(() => document.fonts.ready);
    assert.ok(
        await icon.evaluate(
            (i) => getComputedStyle(i, '::before').content !== 'none' && i.getBoundingClientRect().width > 0
        )
    );
    await p.waitForTimeout(300);
    await p.screenshot({ path: path.join(out, 'menu-' + suffix + '.png') });
    await items(m).locator('[href="/studio"]').click();
    await p.waitForURL(/\/studio/);
    await p.locator('.toolbar .back').click();
    await p.waitForURL(/\/recipes$/);
    await menu(m).click();
    await items(m).locator('[href="/assistant"]').click();
    await p.locator('.overview').waitFor();
    assert.equal(await items(m).isVisible(), false);
    console.log('PASS Food Plan, Studio and assistant navigation', suffix);
}
async function setup(id, m, lang) {
    await open(id, lang === 'da', m);
    await navigation(m, lang);
    const h = await headers();
    const st = await status();
    assert.equal(st.preferences, null);
    assert.equal(st.scheduleIssue, 'save_location_first');
    assert.ok(st.emailEnabled && st.weeklyEnabled);
    const tryPut = async (patch, code, error) => {
        const res = await p.request.put(api + '/assistant/preferences', {
            headers: h,
            data: { ...wanted, ...patch }
        });
        assert.equal(res.status(), code);
        assert.equal((await res.json()).code, error);
    };
    await tryPut({}, 409, 'save_location_first');
    await tryPut({ notify: false }, 409, 'save_location_first');
    await tryPut({ kcalMin: 1900 }, 400, 'invalid_calories');
    await tryPut({ visits: 3 }, 400, 'invalid_visits');
    await tryPut({ language: 'es' }, 400, 'invalid_language');
    await tryPut({ weekly: false }, 400, 'notify_requires_weekly');
    assert.equal((await status()).preferences, null);
    await p.locator('[name=kcalMin]').fill('1400');
    await p.locator('[name=kcalMax]').fill('1800');
    await p.locator('.weekly input').check();
    await p.locator('input[value=da]').check();
    await p.locator('.notify input').check();
    await p.locator('.location-trigger').waitFor();
    await shot('setup-' + lang);
    await p.locator('.location-trigger').click();
    await shot('location-' + lang);
    await p.locator('.lookup button').last().click();
    await p.locator('.location-trigger').filter({ hasText: 'GPS' }).waitFor();
    await p.locator('.location-body details summary').click();
    await p.locator('.chains>div').filter({ hasText: 'Lidl' }).locator('select').selectOption('exclude');
    await p.locator('.location-body details summary').click();
    await p.locator('.location-body .actions .btn-brand-alt').click();
    await p.locator('.location-trigger').waitFor({ state: 'detached' });
    assert.equal((await status()).preferences, null);
    await save(wanted);
    await p.reload();
    await checkForm(wanted);
    await p.evaluate(() => scrollTo(0, 0));
    await shot('saved-' + lang);
    assert.equal(await p.evaluate(() => document.documentElement.scrollWidth > innerWidth), false);
    await menu(m).click();
    await items(m).locator('button').last().click();
    await p.waitForFunction(() => !localStorage.getItem('authToken'));
    await login(id);
    await p.goto(site + '/assistant');
    await checkForm(wanted);
    console.log('PASS', id, 'exact values, location recovery, reload and sign-out/sign-in');
    await p.locator('[name=proteinMin]').fill('141');
    await p.locator('.save-bar button').click();
    await p.locator('.save-bar [role=alert]').waitFor();
    await shot('invalid-' + lang);
    assert.deepEqual((await status()).preferences, wanted);
    await p.locator('[name=proteinMin]').fill('120');
    await p.locator('input[value=en]').check();
    await p.locator('.notify input').uncheck();
    await save({ ...wanted, language: 'en', notify: false });
    await p.locator('.notify input').check();
    await save({ ...wanted, language: 'en' });
    await p.locator('.weekly input').uncheck();
    await save({ ...wanted, weekly: false, notify: false, language: 'en' });
    await p.reload();
    await checkForm({ ...wanted, weekly: false, notify: false, language: 'en' });
    await p.locator('.weekly input').check();
    await p.locator('input[value=da]').check();
    await save({ ...wanted, notify: false });
    await p.locator('.notify input').check();
    await save(wanted);
    await tryPut({ avoid: ['fish', ''] }, 400, 'invalid_avoid');
    assert.deepEqual((await status()).preferences, wanted);
    console.log('PASS', id, 'invalid handling, opt-out, DA/EN with and without mail');
    await p.context().close();
}
async function desktop() {
    const { randomBytes, createHash } = require('node:crypto');
    await open('legacy');
    const client_id = 'https://chatgpt.com/oauth/codex/client.json',
        resource = 'https://api.example.invalid/mcp';
    const redirect_uri = 'http://127.0.0.1:58429/callback';
    const code_verifier = randomBytes(48).toString('base64url');
    const code_challenge = createHash('sha256').update(code_verifier).digest('base64url');
    const params = {
        client_id,
        redirect_uri,
        resource,
        response_type: 'code',
        state: 'test-fixture',
        code_challenge,
        code_challenge_method: 'S256',
        scope: 'recipes.read pantry.read groceries.read foodplan.read preferences.read offers.read offline_access'
    };
    const start = await p.request.get(api + '/oauth/authorize', { params, maxRedirects: 0 });
    assert.equal(start.status(), 302);
    const request = new URL(start.headers().location).searchParams.get('request');
    await p.goto(site + '/assistant?request=' + request);
    await p.locator('main .actions').waitFor();
    await shot('mcp-consent');
    const result = await p.request.post(api + '/assistant/consent', {
        headers: await headers(),
        data: { request, allow: true }
    });
    const code = new URL((await result.json()).redirect).searchParams.get('code');
    const token = await p.request.post(api + '/oauth/token', {
        form: { client_id, redirect_uri, resource, code, code_verifier, grant_type: 'authorization_code' }
    });
    assert.equal(token.status(), 200);
    const bearer = (await token.json()).access_token;
    const rpc = (method, params = {}) =>
        p.request.post(api + '/mcp', {
            headers: { authorization: 'Bearer ' + bearer },
            data: { jsonrpc: '2.0', id: 1, method, params }
        });
    const tools = (await (await rpc('tools/list')).json()).result.tools;
    assert.equal(tools.length, 10);
    assert.ok(!tools.some((x) => x.name === 'save_week'));
    const call = async (name, args = {}) =>
        (await (await rpc('tools/call', { name, arguments: args })).json()).result.structuredContent;
    const settings = await call('get_preferences');
    assert.deepEqual(settings.planning, wanted);
    assert.equal(settings.hasLocation, true);
    assert.ok(!JSON.stringify(settings).includes('55.396'));
    assert.equal((await call('get_week', { start: '2027-01-04' })).entries.length, 28);
    assert.ok((await call('get_groceries')).items.length > 0);
    assert.equal((await call('get_pantry')).items.length, 0);
    await require('./desktop-oauth.cjs')(p, api, site, await headers(), wanted, { client_id, redirect_uri }, rpc);
    await p.goto(site + '/assistant');
    await p.locator('.connections details summary').click();
    await shot('mcp-authorized');
    await p.locator('.connections .btn-outline-danger').click();
    await p.locator('.connections details').waitFor({ state: 'detached' });
    assert.equal((await rpc('tools/list')).status(), 401);
    assert.deepEqual((await status()).preferences, wanted);
    console.log(
        'PASS desktop PKCE consent, 10 tools, exact preferences, 28 approved meals, pantry, groceries, revocation and Sunday independence'
    );
    await p.context().close();
}
async function suite() {
    if (stage === 'desktop') return desktop();
    if (stage === 'flex') {
        for (const [da,m,from] of [[true,true,'grocery'],[false,false,'assistant']]) {
            await open('fresh',da,m);
            if (m) await p.evaluate(() => localStorage.setItem('recipehub-theme','dark'));
            const dates = async () => {
                await p.locator('app-period select').selectOption('custom');
                await p.locator('app-period [name=start]').fill('2026-12-29');
                await p.locator('app-period [name=end]').fill('2027-01-03');
                assert.equal(await p.evaluate(() => document.documentElement.scrollWidth > innerWidth),false);
            };
            await p.goto(site + '/food-plan');
            await dates();
            await p.locator('.assistant-shortcut').click();
            await p.locator('.interactive').waitFor();
            assert.equal(await p.locator('app-period [name=start]').inputValue(),'2026-12-29');
            assert.equal(await p.locator('app-period [name=end]').inputValue(),'2027-01-03');
            await p.goto(site + '/grocery');
            await p.locator('.shopping-controls button[aria-expanded]').click();
            await p.locator('app-deal-planner > section > label input:checked').waitFor();
            await dates();
            if (da) await p.locator('.shopping-controls input').fill('Eggs');
            await shot('grocery-period-' + (da?'da':'en'));
            if (from === 'assistant') {
                // Exercise the original in-browser planner separately with isolated shelf prices.
                await p.route('**/grocery/nearbyoffers',async r => {
                    const {ingredientNames} = r.request().postDataJSON();
                    const offers = ingredientNames.map(name => ({
                        ingredientName:name,productName:name,productId:name,storeId:'demo',storeName:'Demo',chainName:'Netto',
                        price:12,currency:'DKK',priceStatus:'estimate',priceKind:'regular',matchQuality:'exact',
                        packageSize:['Bananas','Apples','Eggs'].includes(name)?'6 stk':'1 kg'
                    }));
                    await r.fulfill({headers:{'access-control-allow-origin':site},json:{offers,stores:[],providers:[],unmatchedIngredients:[],generatedAtUtc:new Date().toISOString()}});
                });
                await p.locator('app-deal-planner > section > label input').uncheck();
                await p.locator('app-period [name=start]').fill('2027-01-12');
                await p.locator('app-period [name=end]').fill('2027-01-17');
                await p.locator('app-deal-planner .generate').click();
                await p.locator('app-deal-planner .inspect').click();
                await p.locator('app-deal-planner .confirm-week').click();
                await p.locator('app-deal-planner .save-state').filter({hasText:'Meals saved'}).waitFor();
                const manual = await p.request.get(api + '/foodplan?start=2027-01-12&end=2027-01-17',{headers:await headers()});
                assert.equal((await manual.json()).length,24);
                console.log('PASS original browser Grocery Planner manual review and six-day save');
                await p.goto(site + '/assistant');
                await dates();
                await p.locator('app-period [name=override]').fill('500');
            }
            const result = p.waitForResponse(r => r.url().endsWith('/assistant/prepare'),{timeout:40000});
            await p.locator(from === 'assistant' ? '.prepare-period' : 'app-deal-planner .generate').click();
            const response = await result;
            assert.equal(response.status(),200);
            const operationId = response.request().postDataJSON().operationId;
            await p.waitForURL(site+'/assistant?draft='+operationId);
            const draft = await (await p.request.get(api + '/assistant/draft/' + operationId,{headers:await headers()})).json();
            assert.equal(draft.report.effectiveBudget, da?394.29:500);
            assert.deepEqual(draft.report.targets.avoid, da ? [...wanted.avoid,'Eggs'] : wanted.avoid);
            if (da) assert.ok(draft.days.flat().every(m => m.items.every(i => i.name !== 'Eggs')));
            await p.locator('.decisions').waitFor();
            assert.equal(await p.locator('main .week > div').count(),6);
            assert.equal(await p.evaluate(() => document.documentElement.scrollWidth > innerWidth),false);
            if (m) {
                const viewport = p.viewportSize();
                await p.setViewportSize({...viewport,height:await p.evaluate(() => document.documentElement.scrollHeight)});
                await shot('six-day-da-mobile');
                await p.setViewportSize(viewport);
                await p.locator('.decisions .btn-primary').click();
                await p.locator('.saved-period').waitFor();
                await shot('saved-six-day-da-mobile');
            } else {
                assert.equal(draft.changes.previous.length,24);
                assert.ok(await p.locator('.decisions .btn-primary').isDisabled());
                await p.locator('main section input[type=checkbox]').check();
                await p.locator('.decisions .btn-primary').click();
                await p.locator('.saved-period').waitFor();
            }
            await p.context().close();
            console.log('PASS custom period from',from,'saved',da?'Danish mobile':'English desktop');
        }
        return;
    }
    if (stage === 'setup') {
        await setup('legacy', false, 'en');
        await setup('fresh', true, 'da');
    } else if (stage === 'nav') {
        for (const [m, l] of [
            [false, 'da'],
            [true, 'en']
        ]) {
            await open('legacy', l === 'da', m);
            await navigation(m, l);
            await p.context().close();
        }
    } else if (stage === 'restart' || stage === 'noemail') {
        for (const id of ['legacy', 'fresh']) {
            await open(id);
            await p.goto(site + '/assistant');
            await checkForm(wanted);
            const s = await status();
            assert.equal(s.emailEnabled, stage === 'restart');
            if (stage === 'noemail') {
                const res = await p.request.put(api + '/assistant/preferences', {
                    headers: await headers(),
                    data: wanted
                });
                assert.equal(res.status(), 409);
                assert.equal((await res.json()).code, 'email_unavailable');
                assert.deepEqual((await status()).preferences, wanted);
                await p.locator('.save-bar button').click();
                await p.locator('.save-bar [role=alert]').waitFor();
                await shot('mail-disabled');
            }
            console.log('PASS', id, stage, 'fresh process and login, preferences unchanged');
            await p.context().close();
        }
    } else if (stage === 'sunday') {
        for (const id of ['legacy', 'fresh']) {
            await open(id, id === 'fresh', id === 'fresh');
            await p.goto(site + '/assistant');
            let s = await status();
            for (let i = 0; i < 60 && s.proposalState !== 'ready'; i++) {
                await p.waitForTimeout(500);
                s = await status();
            }
            await p.reload();
            console.log(id, s.proposalState, s.nextProposalUtc);
            assert.equal(s.proposalState, 'ready');
            assert.equal(s.nextProposalUtc, '2027-01-10T08:00:00Z');
            await p.locator('.review').waitFor();
            await shot('ready-' + id);
            const list = async () =>
                (await (await p.request.get(api + '/grocery/list', { headers: await headers() })).json()).items;
            assert.equal((await list()).length, 0);
            await p.locator('.review').click();
            await p.locator('.decisions').waitFor();
            assert.equal((await list()).length, 0);
            await shot('review-' + id);
            const approve = id === 'legacy';
            await p
                .locator('.decisions button')
                .nth(approve ? 1 : 0)
                .click();
            await p.locator('main [role=status]').waitFor();
            assert.equal((await list()).length > 0, approve);
            assert.equal((await status()).proposalState, approve ? 'saved' : 'discarded');
            await p.goto(site + '/assistant');
            await p.locator('.proposals').waitFor();
            await shot('decision-' + id);
            console.log('PASS Sunday, review before writes,', approve ? 'approval' : 'discard');
            await p.context().close();
        }
    } else if (stage === 'summer') {
        await open('fresh', true, true);
        const s = await status();
        assert.equal(s.nextProposalUtc, '2027-03-28T07:00:00Z');
        assert.equal(s.proposalState, 'discarded');
        console.log('PASS next Sunday at 09:00 Copenhagen after the spring DST change');
    } else throw Error('Unknown fixture stage');
}

(async () => {
    fs.mkdirSync(out, { recursive: true });
    browser = await chromium.launch({ channel: 'chrome', headless: true });
    try {
        await suite();
    } catch (e) {
        if (p) {
            await shot('failure');
            await p.context().unrouteAll({behavior:'wait'});
        }
        throw e;
    } finally {
        await browser.close();
    }
})();
