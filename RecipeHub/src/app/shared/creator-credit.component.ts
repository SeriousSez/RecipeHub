import { Component, Input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslateModule } from '@ngx-translate/core';

@Component({
  selector: 'app-creator-credit',
  imports: [RouterLink, TranslateModule],
  template: `
    @if (recipe.creator?.trim(); as name) {
      @if (recipe.creatorPublic === true && !editing) {
        <a [routerLink]="['/@' + name]" [attr.target]="newTab ? '_blank' : null" rel="noopener"
           (click)="$event.stopPropagation()">{{ handle ? '@' : '' }}{{ name }}</a>
      } @else {
        {{ handle ? '@' : '' }}{{ name }}
      }
    } @else {
      {{ 'profile.unavailableCreator' | translate }}
    }
  `,
  styles: [`
    :host { position:relative; z-index:1; overflow-wrap:anywhere; cursor:text }
    a { color:inherit; font-weight:600; display:inline-block; max-width:100%;
      padding-block:.25em; min-height:24px; text-decoration:underline;
      text-decoration-color:color-mix(in srgb,currentColor 60%,transparent); text-underline-offset:.2em }
    a:hover, a:active { color:inherit; text-decoration-color:currentColor; text-decoration-thickness:2px }
    a:focus-visible { outline:2px solid currentColor; outline-offset:1px; border-radius:3px }
    @media(pointer:coarse) { a { min-height:32px; padding-block:.5em } }
  `]
})
export class CreatorCreditComponent {
  @Input({ required:true }) recipe: { creator?: string | null; creatorPublic?: boolean };
  @Input() handle = false;
  @Input() editing = false;
  @Input() newTab = false;
}
