import { CollectionCard, CollectionSummary } from '../collections/collection.service';

export const kinds = ['hero', 'recipes', 'books', 'featured', 'text', 'about', 'image', 'divider', 'gallery', 'split', 'quote', 'categories', 'search', 'social', 'video'] as const;
export type Kind = typeof kinds[number];
export type Block = {
  id: string; kind: Kind; heading: string; body: string; subtitle: string; interests: string;
  align: string; layout: string; position: string; background: string; size: string;
  images?: GalleryPhoto[]; x?:number; y?:number; crop?:string; video?:string;
  photoId?: string; alt: string; links?: { label: string; url: string }[];
  recipeIds?: string[]; bookIds?: string[]; source: string; columns: number; hidden: boolean;
};
export const fonts: Record<string, string> = {
  classic: 'Georgia, serif', modern: 'Arial, sans-serif', humanist: '"Segoe UI", sans-serif',
  literary: '"Palatino Linotype", Palatino, Georgia, serif', mono: 'Consolas, monospace',
  bookSerif:'Cambria, Charter, serif', rounded:'"Trebuchet MS", sans-serif', grotesk:'"Helvetica Neue", Helvetica, Arial, sans-serif'
};
export const sizes = ['small', 'medium', 'large'];
export const styleOptions = {
  headingFont: Object.keys(fonts), bodyFont: Object.keys(fonts), scale: sizes, width: ['narrow','standard','wide'],
  space: sizes, cards: ['plain','paper','ruled'], ratio: ['landscape','square','portrait'], radius: sizes,
  buttons: ['solid','outline','link'], header: ['inline','stacked','compact']
};
export const colors = ['background','ink','accent'] as const;
export type Style = Record<keyof typeof styleOptions | typeof colors[number], string>;
export interface GalleryPhoto { photoId:string; alt:string; caption:string; x:number; y:number; crop:string }
export interface Asset { id:string; alt:string; caption:string; bytes:number; usage:string[] }
export interface Media { bytes:number; limit:number; photos:Asset[] }
export interface Settings {
  logoId?:string; align:string; sticky:boolean; footer:string; footerText:string; social:{label:string;url:string}[];
}
export interface Page {
  id:string; title:string; slug:string; blocks:Block[]; published:boolean; hidden:boolean;
  description:string; metaTitle:string; noIndex:boolean; shareId?:string;
}
export interface Nav {
  id:string; kind:'page'|'group'|'external'|'book'; label:string; pageId?:string; sectionId?:string;
  bookId?:string; url?:string; hidden?:boolean; parentId?:string;
}
export interface MenuLink { label:string; url:string; children?:MenuLink[]; pageId?:string; sectionId?:string }
export interface Site {
  schemaVersion:1|2; title:string; style:Style; blocks:Block[];
  pages?:Page[]; homeId?:string; navigation?:Nav[]; settings?:Settings;
}
export interface Website extends Site { schemaVersion:2; pages:Page[]; homeId:string; navigation:Nav[]; settings:Settings }

export const reserved = ['collections','photos','books','api','studio','profile','admin','account','login','settings','preview','draft','edit','sitemap','assets'];
export function slugAllowed(slug:string,pages:Page[],id:string) {
  return /^[a-z0-9]+(-[a-z0-9]+)*$/.test(slug) && slug.length<=64 && !reserved.includes(slug) &&
    !pages.some(p=>p.id!==id && p.slug===slug);
}
export function newPage(title:string,pages:Page[],source?:Page):Page {
  let n=1;
  while (!slugAllowed('page-'+n,pages,'')) n++;
  const blocks = source ? structuredClone(source.blocks).map(b=>({...b,id:crypto.randomUUID()})) : [createBlock('hero',title)];
  return { hidden:false, noIndex:false, description:'', metaTitle:'', ...source, id:crypto.randomUUID(),
    slug:'page-'+n, title:title.slice(0,100), blocks, published:false };
}
export function website(site:Site, home:string):Website {
  if (site.schemaVersion===2) return site as Website;
  const page = { ...newPage(home,[]), id:'20000000-0000-4000-8000-000000000001', slug:'home', published:true, blocks:site.blocks };
  return {...site, schemaVersion:2, homeId:page.id, blocks:[], pages:[page],
    settings:{align:'center',sticky:false,footer:'inline',footerText:'',social:[]},
    navigation:[{id:crypto.randomUUID(),kind:'page',label:home,pageId:page.id}]};
}
export function reorder<T>(items:T[], index:number, to:number) {
  const copy = items.slice();
  if (to>=0 && to<items.length && index>=0 && index<items.length) copy.splice(to,0,copy.splice(index,1)[0]);
  return copy;
}
export function contrast(a:string,b:string) {
  function luminance(hex:string) {
    const channels = [1,3,5].map(i=>parseInt(hex.slice(i,i+2),16)/255)
      .map(c=>c<=0.04045 ? c/12.92 : ((c+.055)/1.055)**2.4);
    return .2126*channels[0]+.7152*channels[1]+.0722*channels[2];
  }
  const [x,y]=[luminance(a),luminance(b)].sort((x,y)=>x-y);
  return (y+.05)/(x+.05);
}
export function photoIds(doc:Site) {
  return new Set([doc.settings?.logoId,...(doc.pages || []).flatMap(p=>[p.shareId,...p.blocks.flatMap(b=>
    [b.photoId,...(b.images||[]).map(i=>i.photoId)])])].filter((x):x is string=>!!x));
}

export type Book = Pick<CollectionSummary, 'id'|'slug'|'title'|'description'|'recipeCount'|'hasCover'|'firstPhoto'>;
export interface Rendered {
  document: Site; owner: string; menu?:MenuLink[];
  page?:{ id:string; slug:string; title:string; description:string; shareId?:string; noIndex:boolean };
  recipes: Record<string, CollectionCard[]>; books: Record<string, Book[]>;
}
export interface Edition { id:string; utc?:string }
export interface Revision { history:Edition[]; document: Site; version: string; published: boolean; previous: boolean }
export interface Draft extends Revision { owner: string; visible: boolean }
export const layouts: Partial<Record<Kind, string[]>> = {
  hero: ['full','split','centered','arch'], recipes: ['grid','list','carousel'], books: ['grid','editorial','carousel'],
  gallery:['grid','masonry'], split:['left','right'],
  featured: ['left','right','centered'], divider: ['line','blank']
};
export const icons: Record<Kind, string> = { hero: 'image', recipes:'utensils', books:'book-open',
  featured:'star', text:'align-left', about:'user', image:'image', divider:'minus', gallery:'images', split:'columns', quote:'quote-left',
  categories:'tags', search:'search', social:'link', video:'play-circle' };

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
