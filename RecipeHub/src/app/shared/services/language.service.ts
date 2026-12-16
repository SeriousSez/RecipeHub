import { Injectable } from '@angular/core';
import { TranslateService } from '@ngx-translate/core';

import { registerLocaleData } from '@angular/common';
import da from '@angular/common/locales/da';
import et from '@angular/common/locales/et';
import tr from '@angular/common/locales/tr';

[da, et, tr].forEach(locale => registerLocaleData(locale));

export interface UiLanguage {
    code: string;
    label: string;
}

const STORAGE_KEY = 'recipehub-ui-language';

@Injectable({ providedIn: 'root' })
export class LanguageService {

    public readonly languages: UiLanguage[] = [
        { code: 'da', label: 'Dansk' },
        { code: 'en', label: 'English' },
        { code: 'et', label: 'Eesti' },
        { code: 'tr', label: 'Türkçe' }
    ];

    constructor(private translateService: TranslateService) {
        this.translateService.addLangs(this.languages.map(language => language.code));
        this.translateService.setFallbackLang('en');
    }

    init(): void {
        this.useLanguage(this.getCurrentLanguage());
    }

    getCurrentLanguage(): string {
        const storedLanguage = localStorage.getItem(STORAGE_KEY);
        if (storedLanguage && this.languages.some(language => language.code === storedLanguage)) return storedLanguage;

        const browserLanguage = (this.translateService.getBrowserLang() ?? '').toLowerCase();
        return this.languages.some(language => language.code === browserLanguage) ? browserLanguage : 'en';
    }

    getCurrentRecipeLanguage(): string {
        return this.toRecipeLanguage(this.getCurrentLanguage());
    }

    toRecipeLanguage(language?: string): string {
        const normalized = (language ?? '').trim().toLowerCase().split(/[-_]/)[0];
        return {
            da: 'Danish',
            danish: 'Danish',
            en: 'English',
            english: 'English',
            et: 'Estonian',
            estonian: 'Estonian',
            tr: 'Turkish',
            turkish: 'Turkish'
        }[normalized] ?? 'English';
    }

    setLanguage(code: string): void {
        localStorage.setItem(STORAGE_KEY, code);
        this.useLanguage(code);
    }

    private useLanguage(code: string): void {
        document.documentElement.lang = code;
        this.translateService.use(code);
    }
}
