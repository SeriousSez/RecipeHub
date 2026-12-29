// Protocol simulation on the loopback fixture. Never follow an OAuth redirect off-host.
const assert = require('node:assert/strict');
const { randomBytes, createHash, randomUUID } = require('node:crypto');
const client_id = 'https://chatgpt.com/oauth/client.json';
const redirect_uri = 'https://chatgpt.com/connector_platform_oauth_redirect';
const issuer = 'https://api.example.invalid';
const resource = issuer + '/mcp';
const scope = 'recipes.read pantry.read groceries.read foodplan.read offers.read preferences.read offline_access';

module.exports = async function checkChatGpt(p, api, site, owner, wanted, codex, codexRpc) {
    const http = p.request;
    const token = (form) => http.post(api + '/oauth/token', { form });
    const revoke = (id, value) => http.post(api + '/oauth/revoke', { form: { client_id: id, token: value } });
    const rpc = (bearer, method, params = {}) => http.post(api + '/mcp', {
        headers: bearer ? { authorization: 'Bearer ' + bearer, origin: 'https://chatgpt.com' } : {},
        data: { jsonrpc: '2.0', id: 1, method, params }
    });
    const call = (bearer, name, args = {}) => rpc(bearer, 'tools/call', { name, arguments: args });
    const challenge = await rpc(null, 'initialize');
    assert.equal(challenge.status(), 401);
    const metadata = '/.well-known/oauth-protected-resource/mcp';
    assert.ok(challenge.headers()['www-authenticate'].includes('resource_metadata="' + issuer + metadata + '"'));
    const target = await (await http.get(api + metadata)).json();
    const server = await (await http.get(api + '/.well-known/oauth-authorization-server')).json();
    assert.equal(target.resource, resource);
    assert.deepEqual(target.authorization_servers, [issuer]);
    assert.equal(server.issuer, issuer);
    assert.equal(server.client_id_metadata_document_supported, true);
    assert.equal(server.authorization_response_iss_parameter_supported, true);
    assert.deepEqual(server.code_challenge_methods_supported, ['S256']);
    assert.deepEqual(server.token_endpoint_auth_methods_supported, ['none']);
    assert.deepEqual(server.scopes_supported, target.scopes_supported);
    assert.deepEqual(new Set(target.scopes_supported), new Set(scope.split(' ')));

    function authorization(scopes = scope) {
        const code_verifier = randomBytes(48).toString('base64url');
        const code_challenge = createHash('sha256').update(code_verifier).digest('base64url');
        const params = {
            response_type: 'code', client_id, redirect_uri, scope: scopes, code_challenge,
            code_challenge_method: 'S256', resource, state: 'codex_scheme__oauth_s_' + randomBytes(16).toString('hex'),
            ui_locales: 'en-US'
        };
        return { params, code_verifier };
    }
    const start = (params) => http.get(api + '/oauth/authorize?' + new URLSearchParams(params), { maxRedirects: 0 });
    async function rejected(response, reason, error = 'invalid_request') {
        assert.equal(response.status(), 400, reason);
        assert.ok(!response.headers().location);
        const body = await response.json();
        assert.ok(body.error === error && body.error_description === reason, reason);
        assert.deepEqual(Object.keys(body).sort(), ['error', 'error_description']);
    }
    const sample = authorization().params;
    for (const id of [client_id + '?x', 'https://chatgpt.com.evil.invalid/oauth/client.json',
        'http://127.0.0.1/metadata', 'https://chatgpt.com@evil.invalid/oauth/client.json']) {
        await rejected(await start({ ...sample, client_id: id }), 'unknown_client');
    }
    for (const uri of [codex.redirect_uri, redirect_uri + '/', redirect_uri + '?next=bad',
        redirect_uri + '#fragment', redirect_uri.replace('.com', '.com.evil.invalid')]) {
        await rejected(await start({ ...sample, redirect_uri: uri }), 'redirect_uri_mismatch');
    }
    await rejected(await start({ ...sample, client_id: codex.client_id }), 'redirect_uri_mismatch');
    await rejected(await start([...Object.entries(sample), ['resource', resource]]), 'duplicate_parameter');
    const missing = { ...sample };
    delete missing.resource;
    await rejected(await start(missing), 'missing_resource', 'invalid_target');
    await rejected(await start({ ...sample, resource: issuer }), 'resource_mismatch', 'invalid_target');
    await rejected(await start({ ...sample, code_challenge_method: 'plain' }), 'pkce_s256_required');
    await rejected(await start({ ...sample, code_challenge: 'short' }), 'invalid_code_challenge');
    await rejected(await start({ ...sample, state: '' }), 'invalid_state');
    await rejected(await start({ ...sample, scope: scope + ' foodplan.write' }), 'unsupported_scope', 'invalid_scope');

    async function consent(headers, scopes, allow, inspect = false) {
        const { params, code_verifier } = authorization(scopes);
        const response = await start(params);
        assert.equal(response.status(), 302);
        const request = new URL(response.headers().location).searchParams.get('request');
        const data = { request, allow };
        if (inspect) {
            await p.goto(site + '/assistant?request=' + request);
            await p.locator('main .actions').waitFor();
            assert.ok((await p.locator('main .identity').innerText()).includes(client_id + ' · chatgpt.com'));
            assert.deepEqual(await p.locator('main li small').allTextContents(), scopes.split(' '));
            assert.equal((await http.post(api + '/assistant/consent', { data })).status(), 401);
        }
        const decision = await http.post(api + '/assistant/consent', { headers, data });
        const callback = new URL((await decision.json()).redirect);
        assert.equal(callback.origin + callback.pathname, redirect_uri);
        assert.equal(callback.searchParams.get('state'), params.state);
        assert.equal(callback.searchParams.get('iss'), issuer);
        if (!allow) {
            assert.equal(callback.searchParams.get('error'), 'access_denied');
            assert.ok(!callback.searchParams.has('code'));
            await rejected(await http.post(api + '/assistant/consent', { headers, data }), 'invalid_decision_or_request');
            return;
        }
        const code = callback.searchParams.get('code');
        assert.ok(code);
        return { grant_type: 'authorization_code', client_id, redirect_uri, resource, code, code_verifier };
    }
    const codexDraft = { operationId: randomUUID(), start: '2027-01-11' };
    const prepared = await codexRpc('tools/call', { name: 'prepare_week', arguments: codexDraft });
    assert.ok((await prepared.json()).result.structuredContent.version);
    await consent(owner, scope, false, true);
    const exchange = await consent(owner, scope, true);
    const noTarget = { ...exchange };
    delete noTarget.resource;
    await rejected(await token(noTarget), 'missing_resource', 'invalid_target');
    await rejected(await token({ ...exchange, resource: resource + '/' }), 'resource_mismatch', 'invalid_target');
    await rejected(await token({ ...exchange, ...codex }), 'invalid_or_expired_grant', 'invalid_grant');
    await rejected(await token({ ...exchange, redirect_uri: codex.redirect_uri }), 'redirect_uri_mismatch', 'invalid_grant');
    await rejected(await token({ ...exchange, code_verifier: 'x'.repeat(43) }), 'pkce_verification_failed', 'invalid_grant');
    await rejected(await token({ ...exchange, client_assertion: 'test' }), 'unsupported_client_authentication', 'invalid_client');
    const first = await (await token(exchange)).json();
    assert.ok(first.access_token && first.refresh_token);
    assert.equal(first.scope, scope);
    await rejected(await token(exchange), 'code_already_used', 'invalid_grant');
    assert.equal((await rpc(first.access_token, 'initialize', { protocolVersion: '2025-11-25' })).status(), 200);
    const list = (await (await rpc(first.access_token, 'tools/list')).json()).result.tools;
    assert.equal(list.length, 10);
    assert.ok(!list.some(tool => tool.name === 'save_week'));
    const settings = (await (await call(first.access_token, 'get_preferences')).json()).result.structuredContent;
    assert.deepEqual(settings.planning, wanted);
    assert.ok(settings.hasLocation && !JSON.stringify(settings).includes('55.396'));
    const privateDraft = await call(first.access_token, 'preview_week', { operationId: codexDraft.operationId });
    assert.equal((await privateDraft.json()).result.content[0].text, 'not_found');
    const operationId = randomUUID();
    const draft = await call(first.access_token, 'prepare_week', { operationId, start: '2027-01-11' });
    assert.ok((await draft.json()).result.structuredContent.version);
    const review = id => http.get(api + '/assistant/draft/' + id, { headers: owner });
    assert.equal((await review(operationId)).status(), 200);
    assert.equal((await call(first.access_token, 'save_week', { operationId })).status(), 403);
    assert.equal((await codexRpc('tools/list')).status(), 200);

    // Sunday was saved by legacy and discarded by fresh in the previous stage.
    const login = await http.post(api + '/auth/login', {
        data: { identity: 'fresh@example.invalid', password: 'Testpass1' }
    });
    const other = { authorization: 'Bearer ' + (await login.json()).authToken };
    const narrow = await (await token(await consent(other, 'foodplan.read', true))).json();
    assert.ok(narrow.access_token && !narrow.refresh_token);
    assert.equal((await call(narrow.access_token, 'get_preferences')).status(), 403);
    const week = async bearer => (await (await call(bearer, 'get_week', { start: '2027-01-04' })).json())
        .result.structuredContent.entries.length;
    assert.equal(await week(first.access_token), 28);
    assert.equal(await week(narrow.access_token), 0);

    const refresh = { client_id, grant_type: 'refresh_token', refresh_token: first.refresh_token };
    await rejected(await token(refresh), 'missing_resource', 'invalid_target');
    refresh.resource = resource;
    await rejected(await token({ ...refresh, resource: issuer }), 'resource_mismatch', 'invalid_target');
    await rejected(await token({ ...refresh, scope: 'foodplan.write' }), 'scope_mismatch', 'invalid_scope');
    await rejected(await token({ ...refresh, client_id: codex.client_id }), 'invalid_or_expired_grant', 'invalid_grant');
    await revoke(codex.client_id, first.refresh_token);
    const rotated = await (await token(refresh)).json();
    assert.ok(rotated.refresh_token && rotated.refresh_token !== first.refresh_token);
    assert.equal((await rpc(first.access_token, 'tools/list')).status(), 401);
    assert.equal((await rpc(rotated.access_token, 'tools/list')).status(), 200);
    await rejected(await token(refresh), 'refresh_replay', 'invalid_grant');
    assert.equal((await rpc(rotated.access_token, 'tools/list')).status(), 401);
    assert.equal((await review(operationId)).status(), 404);
    assert.equal((await review(codexDraft.operationId)).status(), 200);
    assert.equal(await week(narrow.access_token), 0);
    assert.equal((await revoke(client_id, narrow.access_token)).status(), 200);
    assert.equal((await rpc(narrow.access_token, 'tools/list')).status(), 401);

    const again = await (await token(await consent(owner, scope, true))).json();
    await p.goto(site + '/assistant');
    await p.locator('.connections details').nth(1).waitFor();
    const clients = await p.locator('.connections .identity').allTextContents();
    const index = clients.findIndex(client => client.startsWith(client_id));
    assert.ok(index >= 0);
    await p.locator('.connections .btn-outline-danger').nth(index).click();
    await p.locator('.connections details').nth(1).waitFor({ state: 'detached' });
    assert.equal((await rpc(again.access_token, 'tools/list')).status(), 401);
    await rejected(await token({ ...refresh, refresh_token: again.refresh_token }), 'inactive_grant', 'invalid_grant');
    assert.equal((await codexRpc('tools/list')).status(), 200);
};
