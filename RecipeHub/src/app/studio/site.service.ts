import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { ConfigService } from '../shared/utils/config.service';
import { LanguageService } from '../shared/services/language.service';
import { Asset, Media, Draft, Rendered, Revision, Site } from './site';

@Injectable({ providedIn: 'root' })
export class SiteService {
  private http = inject(HttpClient);
  private language = inject(LanguageService);
  private root = inject(ConfigService).getApiURI();
  private base = this.root + '/sites';
  private get params() { return { language: this.language.getCurrentRecipeLanguage() }; }
  url(name: string) { return this.base + '/public/' + encodeURIComponent(name); }
  publicSite(name: string, slug = '') { return this.http.get<Rendered | null>(this.url(name), { params: {...this.params, slug} }); }
  draft() { return this.http.get<Draft>(this.base + '/draft', { params: this.params }); }
  preview(page: Site, pageId:string) { return this.http.post<Rendered>(this.base + '/preview', page, { params: {...this.params, pageId} }); }
  store(document: Site, version: string, publish: boolean) {
    return publish ? this.http.post<Revision>(this.base + '/publish', { document, version })
      : this.http.put<Revision>(this.base + '/draft', { document, version });
  }
  profileRecipes() {
    return this.http.get<{id:string; title:string; isPublic:boolean}[]>(this.root + '/recipe/visibility');
  }
  unpublish(version:string) {
    return this.http.post<Revision>(this.base + '/unpublish', {}, { params:{version} });
  }
  restore(version: string, revision: string) {
    return this.http.post<Revision>(this.base + '/restore/' + revision, {}, { params: { version } });
  }
  revision(id:string) { return this.http.get<Site>(this.base + '/history/' + id); }
  media() { return this.http.get<Media>(this.base + '/photos'); }
  describe(asset:Asset) {
    return this.http.put(this.base + '/photos/' + asset.id,{ alt:asset.alt, caption:asset.caption });
  }
  deletePhoto(id:string) { return this.http.delete(this.base + '/photos/' + id); }
  upload(photo: string) { return this.http.post<{id:string}>(this.base + '/photos', { photo }); }
  photo(id: string) { return this.http.get(this.base + '/photos/' + id, { responseType: 'blob' }); }
}
