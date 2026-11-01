import { AbstractControl, FormGroup, ValidationErrors, ValidatorFn } from '@angular/forms';
import { ApiError } from '../http/api-error';

/**
 * Puts ASP.NET model-validation messages onto the matching controls (e.g. "applicant.monthlyIncome").
 * Returns true when every message found a control, so the caller can skip the summary alert.
 */
export function applyServerErrors(form: FormGroup, error: ApiError): boolean {
  let allPlaced = true;
  for (const [path, messages] of Object.entries(error.fieldErrors)) {
    const control = form.get(path);
    if (control) {
      control.setErrors({ ...(control.errors ?? {}), server: messages[0] });
      control.markAsTouched();
    } else {
      allPlaced = false;
    }
  }
  return allPlaced && Object.keys(error.fieldErrors).length > 0;
}

export const Patterns = {
  indianMobile: /^[6-9]\d{9}$/,
  pan: /^[A-Z]{3}P[A-Z]\d{4}[A-Z]$/,
  aadhaar: /^\d{12}$/,
  ifsc: /^[A-Z]{4}0[A-Z0-9]{6}$/,
  gstin: /^\d{2}[A-Z]{5}\d{4}[A-Z][1-9A-Z]Z[0-9A-Z]$/,
  pincode: /^[1-9]\d{5}$/,
  accountNumber: /^\d{9,18}$/,
} as const;

/** Group validator: two controls must hold the same value (password confirmation). */
export function matchValidator(field: string, confirm: string): ValidatorFn {
  return (group: AbstractControl): ValidationErrors | null => {
    const c = group.get(confirm);
    if (!c) return null;
    const mismatch = group.get(field)?.value !== c.value;
    const { mismatch: _, ...rest } = c.errors ?? {};
    c.setErrors(mismatch ? { ...rest, mismatch: 'Passwords do not match.' } : Object.keys(rest).length ? rest : null);
    return null;
  };
}
