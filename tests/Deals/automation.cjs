// Run after GroceryChecks -Automation. All inputs are local synthetic artifacts.
const assert = require('node:assert/strict');
const { createRequire } = require('node:module');
const path = require('node:path');
const frontend = createRequire(path.resolve(__dirname, '../../RecipeHub/package.json'));
const Ajv = frontend('ajv');
const ajv = new Ajv({allowUnionTypes: true});
frontend('ajv-formats')(ajv);
const expected = require('./assistant-tools.json');
const actual = require('../../artifacts/tools.json');
const {days, report, needs, groceries, recovered, partial} = require('../../artifacts/demo.json');
const {candidates} = require('../../.build/assistant/src/app/shared/deals/planner.js');
assert.deepEqual(actual, expected, 'tool schema export is out of date');
const tools = Object.fromEntries(actual.tools.map(t => [t.name, t]));
for (const tool of actual.tools) {
    ajv.compile(tool.inputSchema);
    ajv.compile(tool.outputSchema);
    assert.equal(tool.inputSchema.additionalProperties, false);
    assert.deepEqual(tool.securitySchemes, tool._meta.securitySchemes);
}
assert(ajv.validate(tools.prepare_week.inputSchema, {
    operationId:recovered.operationId, start:'2027-01-04', language:'en', budget:460
}));
assert(!ajv.validate(tools.save_week.inputSchema, {operationId:recovered.operationId, confirmed:true}));
assert(ajv.validate(tools.save_week.outputSchema, recovered));
assert(ajv.validate(tools.get_receipt.outputSchema, recovered));
assert(ajv.validate(tools.get_groceries.outputSchema, groceries));
const shape = tools.prepare_week.outputSchema.properties;
assert(ajv.validate(shape.days, days));
assert(ajv.validate(shape.report, report));
assert(ajv.validate(shape.report, partial));
console.log('PASS 11 input and output schemas, review-only approval, receipt and report shapes');

const ranges = require('../../artifacts/ranges.json');
for (const proposal of ranges) {
    for (const name of ['prepare_week','preview_week'])
        assert(ajv.validate(tools[name].outputSchema,proposal), JSON.stringify(ajv.errors));
    const {dayCount,start,end,operationId,days,report} = proposal;
    assert(ajv.validate(tools.prepare_week.inputSchema,{start,end,operationId}));
    assert(ajv.validate(tools.get_week.inputSchema,{start,end}));
    assert.equal(dayCount,1+(Date.parse(end)-Date.parse(start))/86400000);
    assert.equal(report.dailyPerAdult.length,dayCount);
    assert.equal(days.length,dayCount);
    assert.ok(report.dailyPerAdult.every(d => d.kcal >= 1400 && d.kcal <= 1800 && d.protein >= 120 && d.protein <= 140));
    assert.ok(days.flat().every(m => m.instructions && m.items.length && m.kcal > 0));
    const cook = report.schedule.flatMap(s=>s.cook);
    assert.ok(report.schedule.every(s=>s.day >= 1 && s.day <= dayCount));
    assert.equal(cook.reduce((sum,c)=>sum+c.servings,0),days.flat().filter(d=>d.batch).length * proposal.adults);
}
assert(!ajv.validate(shape.days,[]));
assert(!ajv.validate(shape.days,Array(15).fill(days[0])));
console.log('PASS actual one-, six- and fourteen-day tool outputs, nutrition, private recipes and batch totals');

const imported = groceries.items.filter(x => x.source === 'planner');
assert.equal(groceries.version,recovered.version);
assert.equal(imported.length,needs.length);
for (const row of needs) {
    assert.equal(imported.filter(x => x.sourceWeek === '2027-01-04' && x.name === row.name &&
        x.amountType === row.amountType && x.amount === row.amount).length, 1);
}
assert.equal(groceries.items.filter(x => x.source === 'manual').length,1);
assert.equal(report.purchases.reduce((sum,p) => sum+p.checkout,0), report.checkout);
assert.equal(report.pricedLines, report.shoppingLines);
assert(report.purchases.some(p => p.status === 'verified' && p.kind === 'campaign'));
assert(report.purchases.some(p => p.status === 'estimate' && p.kind === 'regular'));
assert.equal(partial.checkout,null);
assert.equal(partial.remainingBudget,null);
console.log('PASS all synchronized item names, units and quantities, checkout, campaign and regular labels, quota fallback');

const recipes = ['Bacon','Skinke','Tuna','Laks','Dry lentils'].map(name => ({
    id:name, title:'Test', ingredients:[{name,amount:680,amountType:'Gram'}], portions:'4',
    calories:600, proteinGrams:42, preparationMinutes:4, cookingMinutes:15
}));
for (const avoid of [['pork','fish'], ['svinekød','fisk']]) {
    const pool = candidates(recipes,report.targets,avoid);
    assert.deepEqual(pool.filter(m=>m.recipeId).map(m=>m.recipeId), ['Dry lentils']);
}
assert.equal(new Set(days.map(day=>day.map(d=>d.title).join('|'))).size,7);
console.log('PASS English and Danish ingredient exclusions and seven distinct menus');
