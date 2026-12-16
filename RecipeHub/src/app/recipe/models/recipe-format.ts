import { TranslateService } from '@ngx-translate/core';

export function recipeDate(date: string | Date, locale: string): string {
  const value = new Date(date);
  return Number.isNaN(value.getTime()) ? '' : value.toLocaleDateString(locale || 'en', { dateStyle: 'long' });
}

export function recipeDuration(total: number | null, translate: TranslateService): string {
  if (total == null) return '';
  const hours = Math.floor(total / 60);
  const minutes = total % 60;
  if (hours === 0) return `${minutes} ${translate.instant('recipe.minutesShort')}`;
  if (minutes === 0) return `${hours} ${translate.instant('recipe.hoursShort')}`;
  return translate.instant('recipe.hoursMinutesDuration', { hours, minutes });
}

export function recipePortions(portions: string | null | undefined, translate: TranslateService): string {
  const text = portions?.trim() || '1';
  // A yield like "2 pizzas" already includes a noun. Only wrap plain numbers and ranges.
  return /^\d+(?:[.,]\d+)?(?:\s*[-–]\s*\d+)?$/.test(text)
    ? translate.instant('recipe.servesLabel', { portions: text })
    : text;
}

export function recipeUnit(unit: string, translate: TranslateService, amount = 1): string {
  const symbols: Record<string, string> = { Gram: 'g', Kilogram: 'kg', Milliliter: 'ml', Liter: 'l', Ounce: 'oz', Pound: 'lb' };
  if (symbols[unit]) return symbols[unit];
  const unitKey = `recipe.units.${unit}${amount === 1 ? '' : 'Plural'}`;
  const localized = translate.instant(unitKey);
  if (localized && localized !== unitKey) return localized;
  const key = `pantry.units.${unit}`;
  const label = translate.instant(key);
  return label && label !== key ? label.toLocaleLowerCase(translate.currentLang || 'en') : unit;
}
