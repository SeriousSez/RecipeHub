import { Component, OnInit, ViewEncapsulation } from '@angular/core';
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

  ngOnInit(): void {
    this.themeService.init();
    this.languageService.init();
    this.users.listenForLoginChanges?.();
    this.groceries.listen();
  }
}
