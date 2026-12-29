import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ConfigService } from '../shared/utils/config.service';
import { LanguageService } from '../shared/services/language.service';

export interface CollectionInfo {
  title: string;
  description: string;
  slug: string;
  visibility: 'private' | 'public' | 'unlisted';
}
export interface CollectionSummary extends CollectionInfo {
  id: string;
  owner: string;
  version: string;
  recipeCount: number;
  firstPhoto?: string;
  hasCover: boolean;
  createdUtc: string;
  modifiedUtc: string;
  featuredPosition?: number;
}
export interface CollectionCard { id: string; title: string; creator: string; creatorPublic?: boolean; hasPhoto: boolean; categories?:string[] }
export interface CollectionPage {
  schemaVersion: 1;
  collection: CollectionSummary;
  introduction: string;
  cover?: string;
  blocks: { type: 'recipeGrid'; version: 1; recipes: CollectionCard[] }[];
}
export interface CollectionEdit extends CollectionInfo {
  introduction: string;
  recipeIds: string[];
  version?: string;
  cover?: string;
  removeCover?: boolean;
}

export function collectionError(response: HttpErrorResponse) {
  const code = response.error?.code;
  if (response.status === 413) return 'books.image';
  return ['invalid', 'slug', 'limit', 'collision', 'image', 'stale', 'unavailable'].includes(code)
    ? 'books.' + code : 'books.failed';
}

export function collectionSlug(value: string) {
  return value.toLowerCase().replace(/æ/g, 'ae').replace(/ø/g, 'oe').replace(/å/g, 'aa')
    .normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z0-9]+/g, '-')
    .slice(0, 80).replace(/^-|-$/g, '');
}

@Injectable({ providedIn: 'root' })
export class CollectionService {
  private http = inject(HttpClient);
  private language = inject(LanguageService);
  private base = inject(ConfigService).getApiURI();
  private api = this.base + '/collections';
  private get params() { return { language: this.language.getCurrentRecipeLanguage() }; }
  private publicUrl(owner: string, slug: string) {
    return this.api + '/public/' + encodeURIComponent(owner) + '/' + encodeURIComponent(slug);
  }

  mine() { return this.http.get<CollectionSummary[]>(this.api); }
  recipeIds(id: string) { return this.http.get<string[]>(this.api + '/' + id + '/recipe-ids'); }
  get(id: string) { return this.http.get<CollectionPage>(this.api + '/' + id, { params: this.params }); }
  publicList(owner: string) {
    return this.http.get<CollectionSummary[]>(this.api + '/public/' + encodeURIComponent(owner));
  }
  read(owner: string, slug: string) {
    return this.http.get<CollectionPage>(this.publicUrl(owner, slug), { params: this.params });
  }
  bookPhoto(owner:string, slug:string) { return this.publicUrl(owner,slug) + '/cover'; }
  cover(book: CollectionSummary) {
    return book.hasCover ? this.bookPhoto(book.owner, book.slug) + '?v=' + book.version : this.photo(book.firstPhoto);
  }
  photo(id?: string) { return id ? this.base + '/recipe/image/' + id : ''; }
  search(search: string, scope: string, offset: number) {
    return this.http.get<CollectionCard[]>(this.api + '/recipes', { params: { ...this.params, search, scope, offset } });
  }
  save(edit: CollectionEdit, id?: string) {
    return id ? this.http.put<{ id: string }>(this.api + '/' + id, edit)
      : this.http.post<{ id: string }>(this.api, edit);
  }
  append(id: string, recipeId: string) {
    return this.http.put<void>(this.api + '/' + id + '/recipes/' + recipeId, {});
  }
  delete(book: CollectionSummary) {
    return this.http.delete<void>(this.api + '/' + book.id, { params: { version: book.version } });
  }
  feature(ids: string[]) { return this.http.put<void>(this.api + '/featured', ids); }
}
