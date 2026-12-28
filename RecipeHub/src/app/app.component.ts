import { Component, HostListener, OnInit, ViewEncapsulation } from '@angular/core';
import { LanguageService } from './shared/services/language.service';
import { ThemeService } from './shared/services/theme.service';
import { UserService } from './shared/services/user.service';
import { GroceryService } from './shared/services/grocery.service';

@Component({
  selector: 'app-root',
  encapsulation: ViewEncapsulation.None,
  templateUrl: './app.component.html',
  styleUrls: ['./app.component.scss'],
  standalone: false
})
export class AppComponent implements OnInit {
  title = 'Recipe Hub';

  constructor(private languageService: LanguageService, private themeService: ThemeService, private groceries: GroceryService, private users: UserService) { }

  // Back/forward restoration can bypass HTTP revalidation even with no-store.
  @HostListener('window:pageshow', ['$event'])
  onPageShow(event: PageTransitionEvent) {
    if (event.persisted && /^\/(?:@|%40|profile\/|recipe\/)/i.test(location.pathname)) {
      location.reload();
    }
  }

  ngOnInit(): void {
    this.themeService.init();
    this.languageService.init();
    this.users.listenForLoginChanges?.();
    this.groceries.listen();
  }
}
