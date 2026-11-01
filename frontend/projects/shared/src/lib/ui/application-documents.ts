import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { LoansApi } from '../api/apis';
import { ApiError } from '../http/api-error';
import { ApplicationDocumentDto, ApplicationDocumentsDto, DocumentRequirementDto } from '../models';
import { ToastService } from './toast';
import { ErrorAlert, Spinner, StatusBadge } from './widgets';

const MAX_BYTES = 5 * 1024 * 1024;
const ACCEPTED = ['application/pdf', 'image/jpeg', 'image/png'];

interface Preview {
  doc: ApplicationDocumentDto;
  objectUrl: string;
  safeUrl: SafeResourceUrl;
}

/**
 * The documents an application needs. Customers upload or replace (until verified); a Loan Officer previews each
 * file and verifies or rejects it with a reason. Who can do what comes from the server (`canUpload` / `canReview`).
 */
@Component({
  selector: 'nbfc-application-documents',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, DatePipe, StatusBadge, Spinner, ErrorAlert],
  template: `
    <section class="card">
      <div class="card-title">
        <h2>Documents</h2>
        @if (docs(); as d) {
          <span class="muted" style="font-size: .85rem">
            {{ d.uploadedCount }} of {{ d.requiredCount }} uploaded · {{ d.verifiedCount }} verified
          </span>
        }
      </div>

      <nbfc-error [error]="error()" />

      @if (!docs() && !error()) {
        <nbfc-spinner label="Loading documents…" />
      } @else if (docs(); as d) {
        @if (d.canUpload && !d.allUploaded) {
          <p class="muted" style="margin-top: 0">Upload each document below as a PDF, JPG or PNG (up to 5 MB). They are checked by a loan officer before approval.</p>
        }
        @if (d.canReview && !d.allVerified) {
          <div class="alert alert-warn">Verify every document before recommending or approving this application.</div>
        }
        @if (d.allVerified) {
          <div class="alert alert-success">All required documents are verified.</div>
        }

        <ul class="doc-list">
          @for (r of d.requirements; track r.documentType) {
            <li class="doc-row">
              <div class="doc-main">
                <div class="row" style="gap: .5rem">
                  <strong>{{ r.label }}</strong>
                  @if (r.document; as doc) {
                    <nbfc-status [value]="doc.status" />
                  } @else {
                    <span class="badge badge-warn">Required</span>
                  }
                </div>
                <div class="muted" style="font-size: .82rem">{{ r.hint }}</div>
                @if (r.document; as doc) {
                  <div style="font-size: .82rem; margin-top: .25rem">
                    <span class="mono">{{ doc.fileName }}</span>
                    <span class="muted"> · {{ size(doc.sizeBytes) }} · uploaded {{ doc.uploadedAt | date: 'dd MMM, h:mm a' }}</span>
                  </div>
                  @if (doc.status === 'Rejected' && doc.rejectionReason) {
                    <div class="field-error" style="margin-top: .25rem">Rejected: {{ doc.rejectionReason }}</div>
                  }
                }
                @if (rejecting() === r.document?.id) {
                  <div class="row" style="margin-top: .5rem; align-items: flex-end">
                    <label class="field" style="flex: 1; margin: 0">
                      <span>Reason (shown to the customer)</span>
                      <input [(ngModel)]="rejectReason" maxlength="500" placeholder="e.g. Image is blurred; upload a clear copy" />
                    </label>
                    <button type="button" class="btn btn-secondary btn-sm" (click)="rejecting.set(null)">Cancel</button>
                    <button type="button" class="btn btn-danger btn-sm" [disabled]="busy() === r.documentType || rejectReason.trim().length < 5"
                      (click)="review(r, false)">Reject</button>
                  </div>
                }
              </div>

              <div class="doc-actions">
                @if (r.document; as doc) {
                  <button type="button" class="btn btn-ghost btn-sm" [disabled]="busy() === r.documentType" (click)="view(doc)">View</button>
                  @if (d.canReview && doc.status === 'Uploaded' && rejecting() !== doc.id) {
                    <button type="button" class="btn btn-secondary btn-sm" [disabled]="busy() === r.documentType" (click)="startReject(doc)">Reject</button>
                    <button type="button" class="btn btn-success btn-sm" [disabled]="busy() === r.documentType" (click)="review(r, true)">Verify</button>
                  }
                }
                @if (d.canUpload && r.document?.status !== 'Verified') {
                  <label class="btn btn-sm" [class.btn-primary]="!r.document || r.document.status === 'Rejected'"
                    [class.btn-secondary]="r.document?.status === 'Uploaded'" [class.disabled]="busy() === r.documentType">
                    {{ busy() === r.documentType ? 'Uploading…' : r.document ? 'Replace' : 'Upload' }}
                    <input type="file" accept=".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png" hidden
                      [disabled]="busy() === r.documentType" (change)="upload(r, $event)" />
                  </label>
                }
              </div>
            </li>
          }
        </ul>

        @if (preview(); as p) {
          <div class="doc-preview">
            <div class="row-between" style="margin-bottom: .5rem">
              <strong>{{ p.doc.fileName }}</strong>
              <div class="row">
                <a class="btn btn-ghost btn-sm" [href]="p.safeUrl" [attr.download]="p.doc.fileName">Download</a>
                <button type="button" class="btn btn-secondary btn-sm" (click)="closePreview()">Close</button>
              </div>
            </div>
            @if (p.doc.contentType === 'application/pdf') {
              <iframe [src]="p.safeUrl" title="Document preview" style="width: 100%; height: 640px; border: 1px solid var(--border); border-radius: 8px"></iframe>
            } @else {
              <img [src]="p.safeUrl" [alt]="p.doc.fileName" style="max-width: 100%; border: 1px solid var(--border); border-radius: 8px" />
            }
          </div>
        }
      }
    </section>
  `,
  styles: `
    .doc-list { list-style: none; margin: 0; padding: 0; }
    .doc-row { display: flex; gap: 1rem; justify-content: space-between; align-items: flex-start; padding: .85rem 0; border-top: 1px solid var(--border); }
    .doc-row:first-child { border-top: 0; }
    .doc-main { flex: 1; min-width: 0; }
    .doc-actions { display: flex; gap: .4rem; flex-wrap: wrap; justify-content: flex-end; }
    .doc-preview { margin-top: 1rem; border-top: 1px solid var(--border); padding-top: 1rem; }
    label.btn { cursor: pointer; }
    label.btn.disabled { opacity: .55; pointer-events: none; }
  `,
})
export class ApplicationDocumentsPanel {
  private readonly loans = inject(LoansApi);
  private readonly toasts = inject(ToastService);
  private readonly sanitizer = inject(DomSanitizer);

  readonly applicationId = input.required<string>();
  /** The application status; a change reloads the list (e.g. after submission or a decision). */
  readonly applicationStatus = input<string | null>(null);
  /** Emits every time the document state is loaded or changes, so the host can enable submit / approve. */
  readonly changed = output<ApplicationDocumentsDto>();

  protected readonly docs = signal<ApplicationDocumentsDto | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly busy = signal<string | null>(null);
  protected readonly rejecting = signal<string | null>(null);
  protected readonly preview = signal<Preview | null>(null);
  protected rejectReason = '';

  constructor() {
    effect(() => {
      const id = this.applicationId();
      this.applicationStatus();
      untracked(() => this.load(id));
    });
    inject(DestroyRef).onDestroy(() => this.closePreview());
  }

  reload(): void {
    this.load(this.applicationId());
  }

  protected size(bytes: number): string {
    return bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }

  protected upload(r: DocumentRequirementDto, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = ''; // allow picking the same file again after an error
    if (!file) return;
    if (!ACCEPTED.includes(file.type)) return this.toasts.error('Upload a PDF, JPG or PNG file.');
    if (file.size > MAX_BYTES) return this.toasts.error('Files can be at most 5 MB.');

    this.busy.set(r.documentType);
    this.loans.uploadDocument(this.applicationId(), r.documentType, file).subscribe({
      next: (d) => {
        this.busy.set(null);
        this.set(d);
        this.toasts.success(`${r.label} uploaded.`);
      },
      error: (e: ApiError) => {
        this.busy.set(null);
        this.toasts.error(e.message);
      },
    });
  }

  protected view(doc: ApplicationDocumentDto): void {
    this.busy.set(doc.documentType);
    this.loans.documentContent(this.applicationId(), doc.id).subscribe({
      next: (blob) => {
        this.busy.set(null);
        this.closePreview();
        const objectUrl = URL.createObjectURL(blob);
        // A blob: URL made here from the server's own bytes, served with a sniff-checked type.
        this.preview.set({ doc, objectUrl, safeUrl: this.sanitizer.bypassSecurityTrustResourceUrl(objectUrl) });
      },
      error: (e: ApiError) => {
        this.busy.set(null);
        this.toasts.error(e.message);
      },
    });
  }

  protected closePreview(): void {
    const p = this.preview();
    if (p) URL.revokeObjectURL(p.objectUrl);
    this.preview.set(null);
  }

  protected startReject(doc: ApplicationDocumentDto): void {
    this.rejectReason = '';
    this.rejecting.set(doc.id);
  }

  protected review(r: DocumentRequirementDto, approve: boolean): void {
    const doc = r.document;
    if (!doc) return;
    this.busy.set(r.documentType);
    this.loans.reviewDocument(this.applicationId(), doc.id, { approve, reason: approve ? null : this.rejectReason.trim() }).subscribe({
      next: (d) => {
        this.busy.set(null);
        this.rejecting.set(null);
        this.set(d);
        this.toasts.success(`${r.label} ${approve ? 'verified' : 'rejected'}.`);
      },
      error: (e: ApiError) => {
        this.busy.set(null);
        this.toasts.error(e.message);
      },
    });
  }

  private load(id: string): void {
    this.error.set(null);
    this.loans.documents(id).subscribe({
      next: (d) => this.set(d),
      error: (e: ApiError) => this.error.set(e),
    });
  }

  private set(d: ApplicationDocumentsDto): void {
    this.docs.set(d);
    this.changed.emit(d);
  }
}
