import { FormControl, FormGroup } from '@angular/forms';
import { describe, expect, it } from 'vitest';
import { applyServerErrors } from './apply-server-errors';

describe('applyServerErrors', () => {
  it('sets a server error on the matching control', () => {
    const form = new FormGroup({ email: new FormControl('') });

    const unmatched = applyServerErrors(form, { status: 400, errors: { email: ['Email is invalid.'] } });

    expect(form.get('email')?.errors).toEqual({ server: 'Email is invalid.' });
    expect(unmatched).toEqual([]);
  });

  it('returns messages for fields that have no control', () => {
    const form = new FormGroup({ email: new FormControl('') });

    const unmatched = applyServerErrors(form, { status: 400, errors: { other: ['Something else.'] } });

    expect(unmatched).toEqual(['Something else.']);
  });
});