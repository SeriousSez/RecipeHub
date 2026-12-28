import { CollectionCard, CollectionSummary } from '../collections/collection.service';

export const kinds = ['hero', 'recipes', 'books', 'featured', 'text', 'about', 'image', 'divider'] as const;
export type Kind = typeof kinds[number];
export type Block = {
  id: string; kind: Kind; heading: string; body: string; subtitle: string; interests: string;
  align: string; layout: string; position: string; background: string; size: string;
  photoId?: string; alt: string; links?: { label: string; url: string }[];
  recipeIds?: string[]; bookIds?: string[]; source: string; columns: number; hidden: boolean;
};
export const fonts: Record<string, string> = {
  classic: 'Georgia, serif', modern: 'Arial, sans-serif', humanist: '"Segoe UI", sans-serif',
  literary: '"Palatino Linotype", Palatino, Georgia, serif', mono: 'Consolas, monospace'
};
export const sizes = ['small', 'medium', 'large'];
export const styleOptions = {
  headingFont: Object.keys(fonts), bodyFont: Object.keys(fonts), scale: sizes, width: ['narrow','standard','wide'],
  space: sizes, cards: ['plain','paper','ruled'], ratio: ['landscape','square','portrait'], radius: sizes,
  buttons: ['solid','outline','link'], header: ['inline','stacked','compact']
};
export const colors = ['background','ink','accent'] as const;
export type Style = Record<keyof typeof styleOptions | typeof colors[number], string>;
export interface Site { schemaVersion: 1; title: string; style: Style; blocks: Block[] }
export type Book = Pick<CollectionSummary, 'id'|'slug'|'title'|'description'|'recipeCount'|'hasCover'|'firstPhoto'>;
export interface Rendered {
  document: Site; owner: string;
  recipes: Record<string, CollectionCard[]>; books: Record<string, Book[]>;
}
export interface Revision { document: Site; version: string; published: boolean; previous: boolean }
export interface Draft extends Revision { owner: string; visible: boolean }
export const layouts: Partial<Record<Kind, string[]>> = {
  hero: ['full','split','centered','arch'], recipes: ['grid','list'], books: ['grid','editorial'],
  featured: ['left','right','centered'], divider: ['line','blank']
};
export const icons: Record<Kind, string> = { hero: 'image', recipes:'utensils', books:'book-open',
  featured:'star', text:'align-left', about:'user', image:'image', divider:'minus' };

export function createBlock(kind: Kind, heading = ''): Block {
  return { id: crypto.randomUUID(), kind, heading, body:'', subtitle:'', interests:'', align:'left',
    layout: layouts[kind]?.[0] ?? '', position:'center', size:'medium', background:'', alt:'',
    source: kind === 'recipes' ? 'manual' : kind === 'books' ? 'shelf' : '', columns:3, hidden:false };
}

export const themes: Record<string, Style> = {
  editorial: { background:'#faf7ef', ink:'#292e24', accent:'#8e412a', headingFont:'classic',
    bodyFont:'humanist', scale:'medium', width:'standard', space:'large', cards:'plain', ratio:'landscape',
    radius:'small', buttons:'outline', header:'inline' },
  nordic: { background:'#ffffff', ink:'#19251f', accent:'#365e4c', headingFont:'modern',
    bodyFont:'modern', scale:'small', width:'wide', space:'medium', cards:'ruled', ratio:'square',
    radius:'small', buttons:'link', header:'compact' },
  midnight: { background:'#13171a', ink:'#fff7ed', accent:'#e4b675', headingFont:'literary',
    bodyFont:'humanist', scale:'large', width:'standard', space:'large', cards:'plain', ratio:'portrait',
    radius:'medium', buttons:'outline', header:'stacked' },
  mediterranean: { background:'#fff1d9', ink:'#512b20', accent:'#a33d20', headingFont:'literary',
    bodyFont:'classic', scale:'medium', width:'wide', space:'medium', cards:'paper', ratio:'square',
    radius:'large', buttons:'solid', header:'inline' }
};

// Preserve existing writing and selections in each template. Additional custom sections follow.
export function applyTheme(key: string, page: Site): Site {
  const copy = structuredClone(page);
  copy.style = { ...themes[key] };
  const take = (kind: Kind) => {
    const index = copy.blocks.findIndex(b => b.kind === kind);
    return index < 0 ? createBlock(kind) : copy.blocks.splice(index, 1)[0];
  };
  const hero = take('hero'), recipes = take('recipes'), books = take('books'), about = take('about');
  hero.heading ||= page.title;
  if (!recipes.recipeIds?.length && recipes.source === 'manual') recipes.source = 'latest';
  hero.layout = key === 'midnight' ? 'full' : key === 'nordic' ? 'centered' : key === 'mediterranean' ? 'arch' : 'split';
  hero.align = key === 'editorial' ? 'left' : 'center';
  recipes.layout = key === 'mediterranean' ? 'list' : 'grid';
  recipes.columns = key === 'midnight' ? 2 : key === 'nordic' ? 4 : 3;
  books.layout = key === 'editorial' || key === 'mediterranean' ? 'editorial' : 'grid';
  books.columns = key === 'midnight' ? 2 : 3;
  const feature = take('featured');
  if (!feature.recipeIds?.length && recipes.recipeIds?.length) feature.recipeIds = recipes.recipeIds.slice(0,1);
  feature.layout = key === 'midnight' ? 'centered' : 'right';
  const rest = copy.blocks;
  const extra = feature.recipeIds?.length || page.blocks.some(b => b.kind === 'featured') ? [feature] : [];
  copy.blocks = key === 'midnight' ? [hero, ...extra, recipes, about, books] :
    key === 'mediterranean' ? [hero, books, recipes, ...extra, about] :
    key === 'nordic' ? [hero, recipes, about, books, ...extra] : [hero, recipes, books, ...extra, about];
  copy.blocks.push(...rest);
  return copy;
}

export class Timeline {
  past: Site[] = [];
  future: Site[] = [];
  constructor(public page: Site) {}
  change(page: Site) {
    this.past = [...this.past.slice(-49), this.page];
    this.future = [];
    this.page = page;
  }
  undo() {
    if (!this.past.length) return;
    this.future.push(this.page);
    this.page = this.past.pop()!;
  }
  redo() {
    if (!this.future.length) return;
    this.past.push(this.page);
    this.page = this.future.pop()!;
  }
}
