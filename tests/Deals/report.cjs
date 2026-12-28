// Run from the repository root after live qualification. Derived summaries only.
const fs = require('node:fs');
const out = 'artifacts/DEALS1/';
const load = name => JSON.parse(fs.readFileSync(out + 'qualification/' + name + '.json', 'utf8'));
const build = require(require.resolve('esbuild', {paths:[require.resolve('../../RecipeHub/node_modules/@angular/build')]}));
build.buildSync({ entryPoints:['basket', 'planner'].map(name=>'RecipeHub/src/app/shared/deals/'+name+'.ts'),
    bundle:true, platform:'node', outdir:out });
const {priceLine, defaults} = require('../../'+out+'basket.js');
const {candidates, example, planWeek} = require('../../'+out+'planner.js');
const data = load('integrated');
const localDay = result => new Date(result.generatedAtUtc).toLocaleDateString('sv-SE', { timeZone:'Europe/Copenhagen' });
const day = localDay(data);
const terms = ['kyllingebryst','hakket oksekød','æg','kartofler','hytteost','skyr','mælk','havregryn','rugbrød',
    'bananer','æbler','grøntsagsblanding','kikærter','kidneybønner','ris','pasta'];
const names = ['Chicken breast','Lean minced beef','Eggs','Potatoes','Cottage cheese','Skyr','Milk','Oats','Rye bread',
    'Bananas','Apples','Frozen mixed vegetables','Canned chickpeas','Kidney beans','Rice','Pasta'];
const item = name => ({name,amount:1,amountType: ['Eggs','Bananas','Apples'].includes(name)?'Piece':name==='Milk'?'Liter':'Gram'});
const eligible = data.offers.filter(o=>priceLine(item(o.ingredientName),o,defaults(),day));
const distinct = arr => new Set(arr.map(o=>o.ingredientName)).size;
const comparison = [];
const rows = [];
const chainNames = ['Netto','Rema 1000','Lidl','Coop 365discount','Føtex','Bilka','SuperBrugsen','Kvickly','Meny','Spar','Min Købmand'];
const normalize = s => (s||'').toLowerCase().normalize('NFD').replace(/\p{M}/gu,'').replace(/[^\p{L}\d]+/gu,' ').trim();
const key = s=>normalize(s).replace(/ /g,'');
// Reproduce the legacy auto-category predicate on the captured primary Madpris
// page. First store per group, no AI, feedback, generated plural suffix or ranking.
function baseline(q, group, p) {
    if (!p || !data.stores.some(s=>key(s.chainName)===key(p.store))) return false;
    const name=normalize(p.name||group.name), desc=normalize(p.desc||group.desc);
    if (/slik|kiosk|personligpleje|husholdning|bolig|skonhed/.test(key(group.category))) return false;
    if (name.split(' ').some(w=>'snack chips slik bolcher kage dessert drik soda saebe shampoo hund kat'.split(' ').includes(w))) return false;
    return (' '+name+' ').includes(' '+q+' ') || (' '+desc+' ').includes(' '+q+' ') ||
        (!q.includes(' ') && name.split(' ').some(w=>w.startsWith(q)||w.endsWith(q)));
}
for (const [i,q] of terms.entries()) {
    const name = names[i];
    const list = eligible.filter(o=>o.ingredientName===name);
    const old = load('mad-'+q).products.filter(g=>baseline(q,g,g.stores[0]));
    comparison.push([name,q,old.length,old.slice(0,4).map(g=>g.stores[0].name).join(' / '),
        ...['Madpris','ShelfAtlas'].map(source=>list.filter(o=>o.provider===source).length)]);
    for (const source of ['ShelfAtlas','Madpris']) {
        const sample = list.filter(o=>o.provider===source);
        const first = sample[0] ?? data.offers.find(o=>o.provider===source && o.ingredientName===name);
        const term = name==='Eggs' && source==='Madpris'?'frilandsæg':q;
        rows.push([name,term,source,sample.length,first?.chainName,first?.productName,first?.packageSize,first?.price,
            first?.matchQuality,first?.priceStatus,first?.validFrom?.slice(0,10),first?.validTo?.slice(0,10),first?.lastSeen,
            first?.productUrl||first?.productId, !first?'No accepted title':sample.length?'Eligible':
                first.matchQuality==='uncertain'?'Ambiguous product':/beans|chickpeas/.test(name)?'No confirmed drained weight':'Check validity or package']);
    }
}
const matrix = [...new Set([...chainNames, ...data.stores.map(s => s.chainName)])].map(c=>{
    const stores = data.stores.filter(s=>s.chainName===c);
    const offers = eligible.filter(o=>o.chainName===c);
    return [c,stores.length,stores[0]?.distanceKm,...['Madpris','ShelfAtlas'].map(s=>distinct(offers.filter(o=>o.provider===s))),
        distinct(offers),[...new Set(offers.map(o=>o.ingredientName))].join(', ')];
});
const csv = (name,header,rows) => fs.writeFileSync(out+name+'.csv','\ufeff'+[header,...rows].map(row=>
    row.map(v=>'"'+String(v??'').replace(/^[=+@-]/,"'$&").replaceAll('"','""')+'"').join(',')).join('\r\n')+'\r\n');
csv('chain-coverage',['Chain','Stores','Nearest km','Madpris terms','ShelfAtlas terms','Union','Eligible ingredients'],matrix);
csv('examples',['Ingredient','Query','Source','Eligible rows','Chain','Example','Pack','DKK','Match','Price status','From','Through','Observed','Link or ID','Outcome'],rows);
csv('quality',['Ingredient','Primary DK term','Legacy title/description hits','First legacy examples','Eligible Madpris','Eligible ShelfAtlas'],comparison);
console.table(matrix.map(r=>r.slice(0,6)));
console.table(comparison.map(r=>[r[0],r[2],r[4],r[5]]));
console.log('Totals',data.stores.length, distinct(eligible), distinct(eligible.filter(o=>o.provider==='Madpris')),
    distinct(eligible.filter(o=>o.provider==='ShelfAtlas')), 'legacy',comparison.filter(r=>r[2]).length);
const observed = load('plan-search');
if (localDay(observed) !== day) throw Error('Use captures from the same qualification day');
const runs = ['initial','tuned','integrated','plan-search'].filter(name =>
    fs.existsSync(out+'qualification/'+name+'.json')).map(name=>[name,load(name)]);
csv('performance',['Run','Generated UTC','Provider','Status','Completed','Requested','Cache hits','Elapsed ms'],
    runs.flatMap(([label,run])=>run.providers.map(p=>[label,run.generatedAtUtc,p.provider,p.status,p.completed,p.requests,p.cacheHits,p.elapsedMs])));
const t=example();
const p=planWeek(candidates([],t,['pork','fish']),t,observed,[],defaults(),3,day);
const b=p.strategies.convenient;
csv('strategies',['Strategy','Covered','Total','Missing','Branches','Checkout or subtotal DKK','Purchased amount consumed DKK','Estimate count'],
    ['single','convenient','multi'].map(strategy=>{
        const basket = p.strategies[strategy];
        const stores = new Set(basket.lines.map(l=>l.offer.chainName+' '+l.offer.storeAddress));
        return [strategy,basket.covered,basket.total,basket.missing.join(', '),[...stores].join(', '),basket.checkout,basket.consumption,basket.estimates];
    }));
console.log(p.kcal,p.protein,p.minutes,b.checkout,b.consumption,p.strategies.single.missing,p.strategies.multi.checkout);
csv('basket',['Ingredient','Unit','Need','Product','Packages','Size','Left','Checkout DKK','Consumed DKK','Source','Price status','Chain','Branch','km','Observed','From','Through'],
    b.lines.map(l=>[l.name,l.unit,l.needed,l.offer.productName,l.packages,l.size,l.remaining,l.checkout,l.consumption,l.offer.provider,l.offer.priceStatus,
        l.offer.chainName,l.offer.storeAddress,l.offer.distanceKm,l.offer.lastSeen,l.offer.validFrom?.slice(0,10),l.offer.validTo?.slice(0,10)]));
