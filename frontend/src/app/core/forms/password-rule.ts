import { AbstractControl, ValidationErrors } from '@angular/forms';

const RULES: { test: (value: string) => boolean; message: string }[] = [
  { test: (value) => value.length >= 8, message: 'Password must be at least 8 characters.' },
  { test: (value) => /[A-Z]/.test(value), message: 'Password needs an upper case letter.' },
  { test: (value) => /[a-z]/.test(value), message: 'Password needs a lower case letter.' },
  { test: (value) => /[0-9]/.test(value), message: 'Password needs a digit.' },
  { test: (value) => /[^a-zA-Z0-9]/.test(value), message: 'Password needs a symbol.' },
];

/** The password rule of the server (DD-15), checked as the Admin types. An empty value is left to "required". */
export function passwordRule(control: AbstractControl<string>): ValidationErrors | null {
  const value = control.value ?? '';
  if (!value) {
    return null;
  }

  const broken = RULES.find((rule) => !rule.test(value));
  return broken ? { password: broken.message } : null;
}

/** Each part of the rule with whether the text meets it, for the checklist under the field. */
export function passwordChecklist(value: string): { label: string; met: boolean }[] {
  return [
    { label: '8 or more characters', met: RULES[0].test(value) },
    { label: 'An upper case letter', met: RULES[1].test(value) },
    { label: 'A lower case letter', met: RULES[2].test(value) },
    { label: 'A digit', met: RULES[3].test(value) },
    { label: 'A symbol', met: RULES[4].test(value) },
  ];
}

const UPPER = 'ABCDEFGHJKLMNPQRSTUVWXYZ';
const LOWER = 'abcdefghijkmnopqrstuvwxyz';
const DIGITS = '23456789';
const SYMBOLS = '!@#$%^&*?-_+=';

function pick(characters: string, random: Uint32Array, index: number): string {
  return characters[random[index] % characters.length];
}

/** A temporary password that meets the rule, from the browser's secure random source. Look-alike characters are left out. */
export function generatePassword(length = 14): string {
  const random = crypto.getRandomValues(new Uint32Array(length * 2));
  const all = UPPER + LOWER + DIGITS + SYMBOLS;
  const chars = [pick(UPPER, random, 0), pick(LOWER, random, 1), pick(DIGITS, random, 2), pick(SYMBOLS, random, 3)];

  for (let index = chars.length; index < length; index++) {
    chars.push(pick(all, random, index));
  }

  // Shuffle so the four guaranteed characters are not always first.
  for (let index = chars.length - 1; index > 0; index--) {
    const swap = random[length + index] % (index + 1);
    [chars[index], chars[swap]] = [chars[swap], chars[index]];
  }

  return chars.join('');
}
