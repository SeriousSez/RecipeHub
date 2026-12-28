// Run with the built SPA under IIS Express on localhost:4200 and the isolated
// Studio fixture after websites.cjs. This test never follows a production URL.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const site='http://localhost:4200';
const api='http://127.0.0.1:55893';
const canonical='https://recipes.sezginsahin.dk';
(async()=>{
  const browser=await chromium.launch({channel:'chrome'});
  try {
    const page=await browser.newPage({viewport:{width:1440,height:960}});
    await page.route('**/*',r=>[site,api].includes(new URL(r.request().url()).origin)?r.continue():r.abort());
    for(const path of ['/@anna','/@anna/recipes','/@anna/collections','/@anna/collections/at-my-table']){
      for(const refresh of [false,true]){
        const response=await (refresh?page.reload():page.goto(site+path));
        assert.equal(response.status(),200);
        const html=await response.text();
        assert.match(response.headers()['cache-control'],/no-store/);
        assert(html.includes('rel="canonical" href="'+canonical+path+'"'));
        assert(html.includes('property="og:url" content="'+canonical+path+'"'));
        assert(html.includes('property="og:title"') && html.includes('property="og:description"'));
        if(!path.endsWith('collections'))assert(html.includes('property="og:image"'));
        await page.locator('app-site-page h1,app-cookbook h1').first().waitFor({timeout:10000});
        assert.equal(await page.locator('link[rel=canonical]').count(),1);
        assert.equal(await page.locator('meta[property="og:title"]').count(),1);
        assert.equal(new URL(await page.locator('link[rel=canonical]').getAttribute('href')).pathname,path);
      }
      console.log('PASS direct, refresh, original HTML, hydrated head',path);
    }
    for(const [path,target] of [['/profile/anna','/@anna'],['/@anna/letters','/@anna/journal']]){
      const res=await page.request.get(site+path,{maxRedirects:0});
      assert.equal(res.status(),302);
      assert.equal(res.headers().location,target);
      assert.match(res.headers()['cache-control'],/no-store/);
      console.log('PASS canonical redirect',path,target);
    }
    for(const path of ['/@anna/notes','/@missing','/@anna/collections/no-such-book','/@anna/notes?slug=recipes']){
      const res=await page.request.get(site+path,{maxRedirects:0});
      assert.equal(res.status(),404);
      assert.match(res.headers()['cache-control'],/no-store/);
      assert.doesNotMatch(await res.text(),/og:|Unfinished notes/);
    }
    const map=await page.request.get(site+'/sitemap.xml');
    assert.equal(map.status(),200);
    assert.match(await map.text(),/\/@anna\/collections\/at-my-table/);
    assert.doesNotMatch(await map.text(),/\/@anna\/(notes|letters)/);
    console.log('PASS sitemap, hidden, missing, query tampering');
  } finally {await browser.close();}
})().catch(err=>{console.error(err);process.exitCode=1;});
