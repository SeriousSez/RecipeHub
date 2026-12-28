import { contrast, newPage, photoIds, reorder, slugAllowed, website } from './site';
import { RecoveryStore } from './recovery';
import { Site, Timeline, applyTheme, createBlock, themes, styleOptions, kinds } from './site';
import en from '../../assets/i18n/en.json';
import da from '../../assets/i18n/da.json';

describe('Profile Studio', () => {
  const page = (): Site => ({
    schemaVersion:1, title:'Garden', style:{...themes['editorial']},
    blocks:[createBlock('hero','Home'), {...createBlock('recipes'),recipeIds:['one','two']},
      {...createBlock('books'),bookIds:['book']}, createBlock('about','Cook'), createBlock('text','Notes')]
  });

  it('upgrades privately, duplicates independently and preserves ordering, visibility and image references',()=>{
    const initial=page();
    initial.blocks[0].photoId='cover';
    const site=website(initial,'Home');
    const copy=newPage('Copy',site.pages,site.pages[0]);
    expect(copy.id).not.toEqual(site.homeId);
    expect(copy.published).toBeFalse();
    expect(copy.blocks[0].id).not.toEqual(site.pages[0].blocks[0].id);
    copy.blocks[0].heading='New';
    expect(initial.blocks[0].heading).toEqual('Home');
    const pages=reorder([...site.pages,copy],1,0);
    expect(pages[0].id).toBe(copy.id);
    expect(slugAllowed('home',pages,copy.id)).toBeFalse();
    for(const slug of ['../test','collections','login','a b','a#b','-slug','a--b','TeSt']) expect(slugAllowed(slug,pages,copy.id)).toBeFalse();
    expect(slugAllowed('summer-2',pages,copy.id)).toBeTrue();
    copy.shareId='share';
    copy.blocks.push({...createBlock('gallery'),hidden:true,images:[{photoId:'one',alt:'',caption:'',crop:'auto',x:10,y:30}]});
    expect([...photoIds({...site,pages,settings:{...site.settings,logoId:'logo'}})].sort()).toEqual(['cover','logo','one','share']);
  });
  it('recovers unsaved website changes across sessions only for their account and separates tabs',()=>{
    const id=crypto.randomUUID();
    const a=new RecoveryStore(id,localStorage);
    const b=new RecoveryStore('other-'+id,localStorage);
    const site=website(page(),'Home');
    a.write('v1',site,site.homeId);
    const later=new RecoveryStore(id,localStorage);
    try {
      expect(later.latest().value.document.title).toBe('Garden');
      expect(later.latest().value.version).toBe('v1');
      expect(later.key).not.toEqual(a.key);
      expect(b.latest()).toBeUndefined();
      b.remove(a.key);
      expect(a.latest().value.active).toBe(site.homeId);
    } finally { later.remove(a.key); }
    expect(later.latest()).toBeUndefined();
  });
  it('computes normal-text contrast for all four templates',()=>{
    expect(contrast('#ffffff','#000000')).toBe(21);
    for(const style of Object.values(themes)){
      expect(contrast(style.ink,style.background)).toBeGreaterThan(4.5);
      expect(contrast(style.accent,style.background)).toBeGreaterThan(4.5);
    }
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
