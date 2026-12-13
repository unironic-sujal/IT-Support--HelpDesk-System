import { FormControl } from '@angular/forms';
import { describe, expect, it } from 'vitest';
import { generatePassword, passwordChecklist, passwordRule } from './password-rule';

describe('passwordRule', () => {
  const check = (value: string) => passwordRule(new FormControl(value, { nonNullable: true }));

  it('accepts a password with every part of the rule', () => {
    expect(check('Test_Pass_1!')).toBeNull();
  });

  it('leaves an empty value to the required rule', () => {
    expect(check('')).toBeNull();
  });

  it.each([
    ['Ab1!', 'Password must be at least 8 characters.'],
    ['alllower1!', 'Password needs an upper case letter.'],
    ['ALLUPPER1!', 'Password needs a lower case letter.'],
    ['NoDigits!!', 'Password needs a digit.'],
    ['NoSymbol123', 'Password needs a symbol.'],
  ])('names what %s is missing', (value, message) => {
    expect(check(value)).toEqual({ password: message });
  });
});

describe('passwordChecklist', () => {
  it('marks each part of the rule as met or not', () => {
    const items = passwordChecklist('abcdefgh1');

    expect(items.map((item) => [item.label, item.met])).toEqual([
      ['8 or more characters', true],
      ['An upper case letter', false],
      ['A lower case letter', true],
      ['A digit', true],
      ['A symbol', false],
    ]);
  });
});

describe('generatePassword', () => {
  it('always meets the rule and is different each time', () => {
    const seen = new Set<string>();

    for (let index = 0; index < 200; index++) {
      const password = generatePassword();
      expect(passwordRule(new FormControl(password, { nonNullable: true }))).toBeNull();
      expect(password).toHaveLength(14);
      seen.add(password);
    }

    expect(seen.size).toBe(200);
  });

  it('leaves out look-alike characters', () => {
    for (let index = 0; index < 100; index++) {
      expect(generatePassword(40)).not.toMatch(/[0O1lI]/);
    }
  });
});
