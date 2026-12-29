import { AfterViewInit, Component, DestroyRef, ElementRef, EventEmitter, Input, Output, ViewChild, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { finalize } from 'rxjs';
import { PublicProfile } from '../account/models/public-profile.interface';
import { FeaturedEditorComponent } from '../collections/featured-editor.component';
import { UserService } from '../shared/services/user.service';
import { Draft } from './site';
import { SiteService } from './site.service';

@Component({
  selector: 'app-profile-settings',
  imports: [FormsModule, RouterLink, TranslateModule, FeaturedEditorComponent],
  templateUrl: './profile-settings.component.html',
  styleUrl: './profile-settings.component.css'
})
export class ProfileSettingsComponent implements AfterViewInit {
  @ViewChild('panel') panel: ElementRef<HTMLDialogElement>;
  @Input({ required:true }) meta: Draft;
  @Input() locked = false;
  @Output() closed = new EventEmitter<void>();
  @Output() saved = new EventEmitter<boolean>();
  @Output() unpublish = new EventEmitter<void>();

  private users = inject(UserService);
  private api = inject(SiteService);
  private i18n = inject(TranslateService);
  private destroy = inject(DestroyRef);
  private account = this.users.getUserId();
  private originalVisibility: boolean;
  profile?: PublicProfile;
  recipes?: {id:string; title:string}[];
  selected: string[] = [];
  saving = false;
  changed = false;
  message = '';
  error = '';
  copied = false;
  manual = false;

  get address() { return new URL('@' + encodeURIComponent(this.meta.owner), document.baseURI).href; }

  ngAfterViewInit() {
    this.panel.nativeElement.showModal();
    this.users.getOwnProfile().pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: profile => this.setProfile(profile),
      error: () => this.error = 'profile.loadError'
    });
    this.api.profileRecipes().pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: recipes => this.recipes = recipes.filter(r => r.isPublic),
      error: () => this.error = 'profile.loadError'
    });
  }

  private setProfile(profile: PublicProfile) {
    this.profile = profile;
    this.originalVisibility = profile.isPublic;
    this.selected = profile.featuredRecipes.map(r => r.id);
    this.changed = false;
  }

  toggle(id:string) {
    if (this.selected.includes(id)) this.selected = this.selected.filter(x => x !== id);
    else if (this.selected.length < 3) this.selected.push(id);
  }

  save() {
    const p = this.profile;
    if (!p || this.account !== this.users.getUserId() || this.saving) return;
    if (p.isPublic && !this.originalVisibility &&
        !confirm(this.i18n.instant(this.meta.published ? 'profile.showWebsite' : 'profile.showFallback'))) return;
    this.saving = true;
    this.error = this.message = '';
    this.users.updatePublicProfile({
      userId:this.account, bio:p.bio, profileTheme:p.profileTheme, isPublic:p.isPublic,
      firstName:p.user.firstName, lastName:p.user.lastName, featuredRecipeIds:this.selected,
      preserveVisibility:p.isPublic === this.originalVisibility,
      preserveFeaturedRecipes:this.selected.join() === p.featuredRecipes.map(r => r.id).join()
    }).pipe(takeUntilDestroyed(this.destroy), finalize(() => this.saving = false)).subscribe({
      next: profile => {
        this.setProfile(profile);
        this.message = 'profile.saved';
        this.saved.emit(profile.isPublic);
      },
      error: () => this.error = 'profile.saveError'
    });
  }

  async share() {
    this.manual = this.copied = false;
    try {
      if (navigator.share) await navigator.share({url:this.address});
      else {
        await navigator.clipboard.writeText(this.address);
        this.copied = true;
      }
    } catch (e) {
      this.manual = (e as Error).name !== 'AbortError';
    }
  }

  close() {
    if (!this.saving && (!this.changed || confirm(this.i18n.instant('profile.discard'))))
      this.panel.nativeElement.close();
  }
}
