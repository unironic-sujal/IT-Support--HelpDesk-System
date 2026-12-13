import { FormControl } from '@angular/forms';
import { describe, expect, it } from 'vitest';
import { notBlank } from './not-blank';

describe('notBlank', () => {
  it('flags text made only of spaces as required', () => {
    expect(notBlank(new FormControl('   '))).toEqual({ required: true });
  });

  it('lets real text, and an empty value (the required rule owns that), through', () => {
    expect(notBlank(new FormControl(' a '))).toBeNull();
    expect(notBlank(new FormControl(''))).toBeNull();
  });
});
