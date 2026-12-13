import { AbstractControl, ValidationErrors } from '@angular/forms';

/** Text made only of spaces counts as empty. It reports the same "required" error, so the message is the usual one. */
export function notBlank(control: AbstractControl): ValidationErrors | null {
  const value = control.value;
  return typeof value === 'string' && value.length > 0 && value.trim().length === 0 ? { required: true } : null;
}
