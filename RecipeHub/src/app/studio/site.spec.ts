import { Site, Timeline, applyTheme, createBlock, themes, styleOptions, kinds } from './site';
import en from '../../assets/i18n/en.json';
import da from '../../assets/i18n/da.json';

describe('Profile Studio', () => {
  const page = (): Site => ({
    schemaVersion:1, title:'Garden', style:{...themes['editorial']},
    blocks:[createBlock('hero','Home'), {...createBlock('recipes'),recipeIds:['one','two']},
      {...createBlock('books'),bookIds:['book']}, createBlock('about','Cook'), createBlock('text','Notes')]
  });

  it('uses stable independent IDs and a bounded undo stack, and clears redo after a fork', () => {
    const original = page();
    const history = new Timeline(original);
    const changed = {...original, blocks:[...original.blocks].reverse()};
    history.change(changed);
    history.undo();
    expect(history.page).toBe(original);
    history.redo();
    expect(history.page).toBe(changed);
    history.undo();
    history.change({...original,title:'Another'});
    expect(history.future.length).toBe(0);
    for (let i=0;i<60;i++) history.change({...original,title:String(i)});
    expect(history.past.length).toBe(50);
    expect(new Set(original.blocks.map(b=>b.id)).size).toBe(original.blocks.length);
  });
  it('creates four distinct editable layouts and retains custom sections and selections', () => {
    const original = page();
    const designs = Object.keys(themes).map(key=>applyTheme(key,original));
    expect(new Set(designs.map(d=>d.blocks.map(b=>b.kind+b.layout).join())).size).toBe(4);
    for (const design of designs) {
      expect(design.blocks.find(b=>b.kind==='recipes')?.recipeIds).toEqual(['one','two']);
      expect(design.blocks.find(b=>b.kind==='books')?.bookIds).toEqual(['book']);
      expect(design.blocks.some(b=>b.id===original.blocks[4].id)).toBeTrue();
      design.style.ink = '#aa0000';
    }
    expect(original.style.ink).toBe(themes['editorial'].ink);
    expect(original.blocks.length).toBe(5);
  });
  it('covers controls, block types and templates in Danish and English', () => {
    expect(Object.keys(en.studio).sort()).toEqual(Object.keys(da.studio).sort());
    for (const key of [...kinds,...Object.keys(themes),...Object.keys(styleOptions), ...Object.values(styleOptions).flat()]) {
      expect((da.studio as Record<string,string>)[key]).toBeTruthy();
      expect((en.studio as Record<string,string>)[key]).toBeTruthy();
    }
  });
});
