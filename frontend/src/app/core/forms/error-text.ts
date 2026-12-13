import { AbstractControl } from '@angular/forms';

/** The first message to show for a control: client validation first, then the API's field error. */
export function errorText(control: AbstractControl, label: string): string | null {
  const errors = control.errors;
  if (!errors) {
    return null;
  }

  if (errors['required']) {
    return `${label} is required.`;
  }
  if (errors['email']) {
    return 'Enter a valid email address.';
  }
  if (errors['minlength']) {
    return `${label} is too short.`;
  }
  if (errors['maxlength']) {
    return `${label} is too long.`;
  }
  if (errors['past']) {
    return `${label} cannot be in the past.`;
  }
  if (errors['min'] || errors['max']) {
    return `${label} is out of range.`;
  }
  if (errors['pattern']) {
    return `${label} is not in the expected format.`;
  }
  if (typeof errors['password'] === 'string') {
    return errors['password'];
  }
  if (typeof errors['server'] === 'string') {
    return errors['server'];
  }

  return `${label} is not valid.`;
}

/** The message to show under a field: only once the user has touched it (or tried to submit). */
export function visibleError(control: AbstractControl, label: string): string | null {
  return control.touched || control.dirty ? errorText(control, label) : null;
}
