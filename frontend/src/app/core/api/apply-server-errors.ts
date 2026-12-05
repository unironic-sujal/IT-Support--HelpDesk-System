import { FormGroup } from '@angular/forms';
import { ApiProblem } from './api-problem';

/**
 * Shows the API's field errors on the matching form controls (error key "server").
 * Returns the messages that matched no control, so the page can show them above the form.
 */
export function applyServerErrors(form: FormGroup, problem: ApiProblem): string[] {
  const unmatched: string[] = [];

  for (const [field, messages] of Object.entries(problem.errors ?? {})) {
    const control = form.get(field);
    if (control) {
      control.setErrors({ server: messages.join(' ') });
      control.markAsTouched();
    } else {
      unmatched.push(...messages);
    }
  }

  return unmatched;
}