import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { NBFC_CONFIG } from '../config';
import {
  AddBankAccountRequest,
  ApplicationDetailDto,
  ApplicationDocumentsDto,
  ApplicationSummaryDto,
  AssessmentDto,
  AuthorityLimitDto,
  BankAccountDto,
  CreateApplicationRequest,
  CreateStaffRequest,
  CustomerCreditCheckDto,
  CustomerDto,
  DashboardDto,
  DecisionRequest,
  DocumentType,
  EmiQuote,
  ExposureDto,
  GoldValuationRequest,
  KycCaseDto,
  KycDecisionRequest,
  LoanAccountDto,
  PagedResult,
  ProductDto,
  RecommendRequest,
  ReviewTaskDetailDto,
  ReviewTaskDto,
  Role,
  SanctionDto,
  SaveProductRequest,
  ScheduleDto,
  SubmitKycRequest,
  UpdateProfileRequest,
  UserDto,
} from '../models';

type Query = Record<string, string | number | boolean | null | undefined>;

function params(q: Query): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(q)) {
    if (v !== null && v !== undefined && v !== '') p = p.set(k, String(v));
  }
  return p;
}

abstract class Api {
  protected readonly http = inject(HttpClient);
  protected readonly base = inject(NBFC_CONFIG).apiBaseUrl;
}

/** Loans service: products, applications, sanctions, dashboard. */
@Injectable({ providedIn: 'root' })
export class LoansApi extends Api {
  products(): Observable<ProductDto[]> {
    return this.http.get<ProductDto[]>(`${this.base}/loans/products`);
  }

  allProducts(): Observable<ProductDto[]> {
    return this.http.get<ProductDto[]>(`${this.base}/loans/products/all`);
  }

  saveProduct(body: SaveProductRequest, existingCode?: string): Observable<ProductDto> {
    return existingCode
      ? this.http.put<ProductDto>(`${this.base}/loans/products/${encodeURIComponent(existingCode)}`, body)
      : this.http.post<ProductDto>(`${this.base}/loans/products`, body);
  }

  quote(amount: number, rate: number, tenureMonths: number): Observable<EmiQuote> {
    return this.http.get<EmiQuote>(`${this.base}/loans/emi-quote`, { params: params({ amount, rate, tenureMonths }) });
  }

  create(body: CreateApplicationRequest): Observable<ApplicationDetailDto> {
    return this.http.post<ApplicationDetailDto>(`${this.base}/loans/applications`, body);
  }

  submit(id: string): Observable<ApplicationDetailDto> {
    return this.http.post<ApplicationDetailDto>(`${this.base}/loans/applications/${id}/submit`, null);
  }

  withdraw(id: string): Observable<ApplicationDetailDto> {
    return this.http.post<ApplicationDetailDto>(`${this.base}/loans/applications/${id}/withdraw`, null);
  }

  mine(): Observable<ApplicationSummaryDto[]> {
    return this.http.get<ApplicationSummaryDto[]>(`${this.base}/loans/applications/mine`);
  }

  list(q: { status?: string; productCode?: string; search?: string; page: number; pageSize: number }): Observable<PagedResult<ApplicationSummaryDto>> {
    return this.http.get<PagedResult<ApplicationSummaryDto>>(`${this.base}/loans/applications`, { params: params(q) });
  }

  get(id: string): Observable<ApplicationDetailDto> {
    return this.http.get<ApplicationDetailDto>(`${this.base}/loans/applications/${id}`);
  }

  recordGoldValuation(id: string, body: GoldValuationRequest): Observable<ApplicationDetailDto> {
    return this.http.post<ApplicationDetailDto>(`${this.base}/loans/applications/${id}/gold-valuation`, body);
  }

  acceptSanction(id: string): Observable<SanctionDto> {
    return this.http.post<SanctionDto>(`${this.base}/loans/applications/${id}/sanction/accept`, null);
  }

  declineSanction(id: string, reason: string): Observable<SanctionDto> {
    return this.http.post<SanctionDto>(`${this.base}/loans/applications/${id}/sanction/decline`, { reason });
  }

  documents(id: string): Observable<ApplicationDocumentsDto> {
    return this.http.get<ApplicationDocumentsDto>(`${this.base}/loans/applications/${id}/documents`);
  }

  /** Multipart upload; the browser sets the boundary, so no Content-Type header here. */
  uploadDocument(id: string, documentType: DocumentType, file: File): Observable<ApplicationDocumentsDto> {
    const form = new FormData();
    form.append('documentType', documentType);
    form.append('file', file, file.name);
    return this.http.post<ApplicationDocumentsDto>(`${this.base}/loans/applications/${id}/documents`, form);
  }

  documentContent(id: string, documentId: string): Observable<Blob> {
    return this.http.get(`${this.base}/loans/applications/${id}/documents/${documentId}/content`, { responseType: 'blob' });
  }

  reviewDocument(id: string, documentId: string, body: { approve: boolean; reason: string | null }): Observable<ApplicationDocumentsDto> {
    return this.http.post<ApplicationDocumentsDto>(`${this.base}/loans/applications/${id}/documents/${documentId}/review`, body);
  }

  dashboard(): Observable<DashboardDto> {
    return this.http.get<DashboardDto>(`${this.base}/loans/dashboard`);
  }
}

/** Credit service: review queue, assessments, decisions, authority limits, exposure. */
@Injectable({ providedIn: 'root' })
export class CreditApi extends Api {
  queue(q: { stage?: string; status?: string; mine?: boolean; page: number; pageSize: number }): Observable<PagedResult<ReviewTaskDto>> {
    return this.http.get<PagedResult<ReviewTaskDto>>(`${this.base}/credit/review-tasks`, { params: params(q) });
  }

  task(id: string): Observable<ReviewTaskDetailDto> {
    return this.http.get<ReviewTaskDetailDto>(`${this.base}/credit/review-tasks/${id}`);
  }

  claim(id: string): Observable<ReviewTaskDto> {
    return this.http.post<ReviewTaskDto>(`${this.base}/credit/review-tasks/${id}/claim`, null);
  }

  recommend(id: string, body: RecommendRequest): Observable<ReviewTaskDto> {
    return this.http.post<ReviewTaskDto>(`${this.base}/credit/review-tasks/${id}/recommend`, body);
  }

  decide(id: string, body: DecisionRequest): Observable<ReviewTaskDto> {
    return this.http.post<ReviewTaskDto>(`${this.base}/credit/review-tasks/${id}/decision`, body);
  }

  assessment(applicationId: string): Observable<AssessmentDto> {
    return this.http.get<AssessmentDto>(`${this.base}/credit/assessments/${applicationId}`);
  }

  /** Customer only: the credit bureau check on the caller's own application. */
  myCreditCheck(applicationId: string): Observable<CustomerCreditCheckDto> {
    return this.http.get<CustomerCreditCheckDto>(`${this.base}/credit/my-assessments/${applicationId}`);
  }

  exposure(customerId: string): Observable<ExposureDto> {
    return this.http.get<ExposureDto>(`${this.base}/credit/exposure/${customerId}`);
  }

  authorityLimits(): Observable<AuthorityLimitDto[]> {
    return this.http.get<AuthorityLimitDto[]>(`${this.base}/credit/authority-limits`);
  }

  updateAuthorityLimit(id: string, body: { maxAmount: number; maxRiskGrade: string; isActive: boolean }): Observable<AuthorityLimitDto> {
    return this.http.put<AuthorityLimitDto>(`${this.base}/credit/authority-limits/${id}`, body);
  }
}

/** Customers service: the signed-in customer's profile, KYC and bank accounts. */
@Injectable({ providedIn: 'root' })
export class CustomersApi extends Api {
  me(): Observable<CustomerDto> {
    return this.http.get<CustomerDto>(`${this.base}/customers/me`);
  }

  updateProfile(body: UpdateProfileRequest): Observable<CustomerDto> {
    return this.http.put<CustomerDto>(`${this.base}/customers/me/profile`, body);
  }

  submitKyc(body: SubmitKycRequest): Observable<CustomerDto> {
    return this.http.post<CustomerDto>(`${this.base}/customers/me/kyc`, body);
  }

  verifyKyc(): Observable<{ status: string }> {
    return this.http.post<{ status: string }>(`${this.base}/customers/me/kyc/verify`, null);
  }

  /** The caller's latest KYC case with each check's result; preferring the one opened for `applicationId`. */
  latestKyc(applicationId?: string): Observable<KycCaseDto> {
    return this.http.get<KycCaseDto>(`${this.base}/customers/me/kyc/latest`, { params: params({ applicationId }) });
  }

  bankAccounts(): Observable<BankAccountDto[]> {
    return this.http.get<BankAccountDto[]>(`${this.base}/customers/me/bank-accounts`);
  }

  addBankAccount(body: AddBankAccountRequest): Observable<BankAccountDto> {
    return this.http.post<BankAccountDto>(`${this.base}/customers/me/bank-accounts`, body);
  }

  setPrimary(accountId: string): Observable<void> {
    return this.http.post<void>(`${this.base}/customers/me/bank-accounts/${accountId}/primary`, null);
  }
}

/** Customers service, staff side: the manual KYC queue (cases the automated checks could not settle). */
@Injectable({ providedIn: 'root' })
export class KycApi extends Api {
  cases(q: { status?: string; page: number; pageSize: number }): Observable<PagedResult<KycCaseDto>> {
    return this.http.get<PagedResult<KycCaseDto>>(`${this.base}/kyc/cases`, { params: params(q) });
  }

  case(id: string): Observable<KycCaseDto> {
    return this.http.get<KycCaseDto>(`${this.base}/kyc/cases/${id}`);
  }

  /** Loan Officer only. Approving resumes the loan saga (credit check); rejecting closes the application. */
  decide(id: string, body: KycDecisionRequest): Observable<KycCaseDto> {
    return this.http.post<KycCaseDto>(`${this.base}/kyc/cases/${id}/decision`, body);
  }
}

/** Disbursements service: loan accounts, payouts and EMI schedules (customers see their own, staff all). */
@Injectable({ providedIn: 'root' })
export class DisbursementsApi extends Api {
  mine(): Observable<LoanAccountDto[]> {
    return this.http.get<LoanAccountDto[]>(`${this.base}/disbursements/loan-accounts/mine`);
  }

  list(q: { status?: string; page: number; pageSize: number }): Observable<PagedResult<LoanAccountDto>> {
    return this.http.get<PagedResult<LoanAccountDto>>(`${this.base}/disbursements/loan-accounts`, { params: params(q) });
  }

  byApplication(applicationId: string): Observable<LoanAccountDto> {
    return this.http.get<LoanAccountDto>(`${this.base}/disbursements/loan-accounts/by-application/${applicationId}`);
  }

  schedule(loanAccountId: string): Observable<ScheduleDto> {
    return this.http.get<ScheduleDto>(`${this.base}/disbursements/loan-accounts/${loanAccountId}/schedule`);
  }
}

/** Identity service: staff user administration (Admin only). */
@Injectable({ providedIn: 'root' })
export class UsersApi extends Api {
  list(q: { search?: string; role?: string; page: number; pageSize: number }): Observable<PagedResult<UserDto>> {
    return this.http.get<PagedResult<UserDto>>(`${this.base}/users`, { params: params(q) });
  }

  createStaff(body: CreateStaffRequest): Observable<UserDto> {
    return this.http.post<UserDto>(`${this.base}/users`, body);
  }

  setRoles(id: string, roles: Role[]): Observable<UserDto> {
    return this.http.put<UserDto>(`${this.base}/users/${id}/roles`, { roles });
  }

  setActive(id: string, active: boolean): Observable<unknown> {
    return this.http.post(`${this.base}/users/${id}/${active ? 'activate' : 'deactivate'}`, null);
  }
}
