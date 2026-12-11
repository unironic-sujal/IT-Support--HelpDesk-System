import { describe, expect, it } from 'vitest';
import { initialsOf } from './avatar';

describe('initialsOf', () => {
  it('uses the first and last name', () => {
    expect(initialsOf('Ravi Requester')).toBe('RR');
    expect(initialsOf('Meera Anne Admin')).toBe('MA');
  });

  it('copes with one name and with blanks', () => {
    expect(initialsOf('Sam')).toBe('SA');
    expect(initialsOf('  ')).toBe('?');
  });
});
