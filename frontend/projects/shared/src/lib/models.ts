// Contracts mirrored from the .NET services (enums are serialized as strings by JsonStringEnumConverter).

export type Role = 'Customer' | 'LoanOfficer' | 'CreditManager' | 'Admin';
export const STAFF_ROLES: readonly Role[] = ['LoanOfficer', 'CreditManager', 'Admin'];

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

// ---------------------------------------------------------------- identity

export interface UserDto {
  id: string;
  fullName: string;
  email: string;
  mobile: string | null;
  userType: 'Customer' | 'Staff';
  roles: Role[];
  isActive: boolean;
}

export interface TokenResponse {
  accessToken: string;
  expiresIn: number;
  user: UserDto;
}

export interface RegisterRequest {
  fullName: string;
  email: string;
  mobile: string;
  password: string;
}

export interface CreateStaffRequest extends RegisterRequest {
  role: Role;
}

// ---------------------------------------------------------------- loans

export type ApplicationStatus =
  | 'Draft' | 'Submitted' | 'KycPending' | 'KycManualReview' | 'CreditCheckPending' | 'UnderReview'
  | 'Sanctioned' | 'DisbursementPending' | 'Disbursed' | 'Rejected' | 'Cancelled';

export type ProductType = 'Personal' | 'Business' | 'Gold';
export type RepaymentType = 'Emi' | 'Bullet';
export type EmploymentType = 'Salaried' | 'SelfEmployed' | 'Business';
export type ResidenceType = 'Owned' | 'Rented' | 'Family' | 'CompanyProvided';
export type GoldItemType = 'Chain' | 'Ring' | 'Bangle' | 'Necklace' | 'Earring' | 'Coin' | 'Other';

export interface ProductDto {
  id: string;
  code: string;
  name: string;
  productType: ProductType;
  isSecured: boolean;
  minAmount: number;
  maxAmount: number;
  minTenureMonths: number;
  maxTenureMonths: number;
  minRateAnnual: number;
  maxRateAnnual: number;
  processingFeePct: number;
  processingFeeMin: number;
  maxFoirPct: number | null;
  maxLtvPct: number | null;
  repaymentTypes: RepaymentType[];
  isActive: boolean;
}

export interface EmiQuote {
  amount: number;
  interestRate: number;
  tenureMonths: number;
  emi: number;
  totalInterest: number;
  totalRepayable: number;
}

export interface ApplicantRequest {
  employmentType: EmploymentType;
  employerName: string | null;
  businessName: string | null;
  businessVintageMonths: number | null;
  gstin: string | null;
  monthlyIncome: number;
  monthlyObligations: number;
  annualTurnover: number | null;
  residenceType: ResidenceType;
  yearsAtResidence: number;
}

export interface CreateApplicationRequest {
  productCode: string;
  amount: number;
  tenureMonths: number;
  repaymentType: RepaymentType;
  purpose: string;
  applicant: ApplicantRequest;
}

export interface ApplicationSummaryDto {
  id: string;
  applicationNumber: string;
  customerId: string;
  productCode: string;
  productType: ProductType;
  requestedAmount: number;
  tenureMonths: number;
  repaymentType: RepaymentType;
  status: ApplicationStatus;
  statusReason: string | null;
  riskGrade: string | null;
  createdAt: string;
  submittedAt: string | null;
}

export interface ApplicantDto extends Omit<ApplicantRequest, 'employmentType' | 'residenceType'> {
  employmentType: EmploymentType;
  residenceType: ResidenceType;
}

export interface GoldItemDto {
  itemType: GoldItemType;
  quantity: number;
  grossWeightGrams: number;
  netWeightGrams: number;
  purityKarat: number;
  itemValue: number;
}

export interface GoldPledgeDto {
  status: 'Proposed' | 'Valued' | 'Pledged' | 'Released';
  packetNumber: string | null;
  totalGrossWeightGrams: number;
  totalNetWeightGrams: number;
  ratePerGram22K: number | null;
  valuationAmount: number | null;
  valuedAt: string | null;
  branchCode: string | null;
  items: GoldItemDto[];
}

export interface SanctionDto {
  id: string;
  sanctionNumber: string;
  sanctionedAmount: number;
  interestRateAnnual: number;
  tenureMonths: number;
  repaymentType: RepaymentType;
  installmentAmount: number;
  processingFee: number;
  gstOnFee: number;
  netDisbursalAmount: number;
  apr: number;
  totalInterest: number;
  totalRepayable: number;
  conditions: string | null;
  status: 'Issued' | 'Accepted' | 'Declined' | 'Expired' | 'Revoked';
  issuedAt: string;
  expiresAt: string;
  acceptedAt: string | null;
  coolingOffEndsAt: string | null;
  declineOrRevokeReason: string | null;
}

export interface StatusHistoryDto {
  fromStatus: ApplicationStatus | null;
  toStatus: ApplicationStatus;
  reason: string | null;
  changedBy: string;
  changedAt: string;
}

export interface ApplicationDetailDto {
  summary: ApplicationSummaryDto;
  purpose: string;
  eligibleAmount: number | null;
  applicant: ApplicantDto;
  gold: GoldPledgeDto | null;
  sanction: SanctionDto | null;
  workflowState: string | null;
  history: StatusHistoryDto[];
}

export interface GoldItemRequest {
  itemType: GoldItemType;
  quantity: number;
  grossWeightGrams: number;
  netWeightGrams: number;
  purityKarat: number;
}

export interface GoldValuationRequest {
  items: GoldItemRequest[];
  ratePerGram22K: number;
  branchCode: string;
}

export interface DashboardDto {
  totalApplications: number;
  byStatus: Record<string, number>;
  byProduct: Record<string, number>;
  totalRequested: number;
  totalSanctioned: number;
  totalDisbursed: number;
  approvalRatePct: number;
}

export interface SaveProductRequest {
  code: string;
  name: string;
  productType: ProductType;
  minAmount: number;
  maxAmount: number;
  minTenureMonths: number;
  maxTenureMonths: number;
  minRateAnnual: number;
  maxRateAnnual: number;
  processingFeePct: number;
  processingFeeMin: number;
  maxFoirPct: number | null;
  maxLtvPct: number | null;
  repaymentTypes: RepaymentType[];
  isActive: boolean;
}

// ---------------------------------------------------------------- credit

export type ReviewStage = 'OfficerReview' | 'CreditApproval';
export type ReviewTaskStatus = 'Open' | 'Claimed' | 'Completed' | 'Cancelled';
export type AssessmentOutcome = 'Eligible' | 'Refer' | 'Ineligible';

export interface ReviewTaskDto {
  id: string;
  applicationId: string;
  applicationNumber: string;
  customerId: string;
  productCode: string;
  requestedAmount: number;
  riskGrade: string;
  outcome: AssessmentOutcome;
  stage: ReviewStage;
  status: ReviewTaskStatus;
  priority: number;
  assignedTo: string | null;
  createdAt: string;
  dueAt: string;
  completedAt: string | null;
  isOverdue: boolean;
}

export interface RuleEvaluation {
  rule: string;
  result: 'Pass' | 'Refer' | 'Fail';
  detail: string;
}

export interface BureauSummaryDto {
  bureau: string;
  score: number | null;
  activeAccounts: number;
  totalOutstanding: number;
  overdueAmount: number;
  maxDpd12M: number;
  enquiries6M: number;
  hasWriteOff: boolean;
  pulledAt: string;
}

export interface AssessmentDto {
  id: string;
  applicationId: string;
  applicationNumber: string;
  customerId: string;
  productCode: string;
  outcome: AssessmentOutcome;
  internalScore: number;
  riskGrade: string;
  requestedAmount: number;
  tenureMonths: number;
  monthlyIncome: number;
  existingEmi: number;
  proposedEmi: number;
  foirPct: number | null;
  ltvPct: number | null;
  goldValuation: number | null;
  eligibleAmount: number;
  recommendedRate: number;
  minRate: number;
  maxRate: number;
  rules: RuleEvaluation[];
  bureau: BureauSummaryDto;
  scorecardVersion: string;
  assessedAt: string;
}

export interface DecisionDto {
  decision: 'Recommend' | 'NotRecommend' | 'Approve' | 'Reject';
  decidedBy: string;
  decidedByName: string;
  decidedByRole: string;
  approvedAmount: number | null;
  approvedRate: number | null;
  approvedTenureMonths: number | null;
  conditions: string | null;
  remarks: string;
  decidedAt: string;
}

export interface ReviewTaskDetailDto {
  task: ReviewTaskDto;
  assessment: AssessmentDto;
  decisions: DecisionDto[];
}

export interface RecommendRequest {
  recommend: boolean;
  remarks: string;
}

export interface DecisionRequest {
  approve: boolean;
  amount: number | null;
  interestRate: number | null;
  tenureMonths: number | null;
  conditions: string | null;
  remarks: string;
}

export interface AuthorityLimitDto {
  id: string;
  role: string;
  productCode: string;
  maxAmount: number;
  maxRiskGrade: string;
  isActive: boolean;
}

export interface ExposureDto {
  customerId: string;
  exposureLimit: number;
  reservedAmount: number;
  utilisedAmount: number;
  available: number;
}

// ---------------------------------------------------------------- customers

export type Gender = 'Male' | 'Female' | 'Other';
export type OccupationType = 'Salaried' | 'SelfEmployed' | 'Business';

export interface AddressDto {
  type: string;
  line1: string;
  line2: string | null;
  city: string;
  district: string | null;
  stateCode: string;
  pincode: string;
}

export interface CustomerDto {
  id: string;
  customerNumber: string;
  firstName: string;
  middleName: string | null;
  lastName: string;
  fullName: string;
  dateOfBirth: string | null;
  gender: Gender | null;
  email: string;
  mobile: string;
  occupationType: OccupationType | null;
  panMasked: string | null;
  aadhaarMasked: string | null;
  kycStatus: string;
  kycVerifiedAt: string | null;
  kycValidUntil: string | null;
  kycDetailsSubmitted: boolean;
  profileComplete: boolean;
  addresses: AddressDto[];
}

export interface UpdateProfileRequest {
  firstName: string;
  middleName: string | null;
  lastName: string;
  dateOfBirth: string;
  gender: Gender;
  occupationType: OccupationType;
  line1: string;
  line2: string | null;
  city: string;
  district: string | null;
  stateCode: string;
  pincode: string;
}

export interface SubmitKycRequest {
  pan: string;
  aadhaarNumber: string;
  consentKyc: boolean;
  consentBureau: boolean;
  consentCommunication: boolean;
}

export interface BankAccountDto {
  id: string;
  accountHolderName: string;
  accountNumberMasked: string;
  ifsc: string;
  bankName: string;
  accountType: 'Savings' | 'Current';
  verificationStatus: 'Pending' | 'Verified' | 'Failed';
  failureReason: string | null;
  isPrimary: boolean;
}

export interface AddBankAccountRequest {
  accountHolderName: string;
  accountNumber: string;
  ifsc: string;
  bankName: string;
  accountType: 'Savings' | 'Current';
}

// ---------------------------------------------------------------- application documents

export type DocumentType = 'PanCard' | 'AddressProof' | 'SalarySlips' | 'BankStatement' | 'IncomeTaxReturns' | 'BusinessProof';
export type DocumentStatus = 'Uploaded' | 'Verified' | 'Rejected' | 'Superseded';

export interface ApplicationDocumentDto {
  id: string;
  documentType: DocumentType;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  status: DocumentStatus;
  uploadedAt: string;
  reviewedAt: string | null;
  rejectionReason: string | null;
}

export interface DocumentRequirementDto {
  documentType: DocumentType;
  label: string;
  hint: string;
  document: ApplicationDocumentDto | null;
}

export interface ApplicationDocumentsDto {
  applicationId: string;
  requirements: DocumentRequirementDto[];
  requiredCount: number;
  uploadedCount: number;
  verifiedCount: number;
  allUploaded: boolean;
  allVerified: boolean;
  /** The signed-in customer owns the application and it is still open for documents. */
  canUpload: boolean;
  /** The signed-in user is a Loan Officer and the application is between submission and the credit decision. */
  canReview: boolean;
}

// ---------------------------------------------------------------- KYC (manual review queue)

export type KycCaseStatus = 'Pending' | 'ManualReview' | 'Verified' | 'Rejected';
export type KycCheckStatus = 'Passed' | 'Failed' | 'Inconclusive' | 'Error';

export interface KycCheckDto {
  checkType: 'Pan' | 'Aadhaar' | 'Ckyc' | 'NameMatch' | 'AgeCheck';
  status: KycCheckStatus;
  provider: string;
  providerReference: string;
  score: number | null;
  detail: string | null;
  checkedAt: string;
}

export interface KycCaseDto {
  id: string;
  customerId: string;
  customerNumber: string;
  customerName: string;
  loanApplicationId: string | null;
  status: KycCaseStatus;
  triggeredBy: 'Saga' | 'Customer';
  startedAt: string;
  completedAt: string | null;
  reviewedBy: string | null;
  decisionReason: string | null;
  checks: KycCheckDto[];
}

/** The applicant's own view of the credit bureau check (internal scorecard details stay staff-only). */
export interface CustomerCreditCheckDto {
  applicationId: string;
  bureau: string;
  bureauScore: number | null;
  bureauPulledAt: string;
  activeAccounts: number;
  enquiries6M: number;
  outcome: AssessmentOutcome;
  riskGrade: string;
  eligibleAmount: number;
  foirPct: number | null;
  ltvPct: number | null;
  rules: RuleEvaluation[];
  assessedAt: string;
}

export interface KycDecisionRequest {
  approve: boolean;
  reason: string;
}

// ---------------------------------------------------------------- disbursements

export type LoanAccountStatus = 'Created' | 'Active' | 'Cancelled' | 'Closed';

export interface DisbursementDto {
  id: string;
  amount: number;
  mode: string;
  status: 'Pending' | 'Succeeded' | 'Failed';
  beneficiaryName: string | null;
  beneficiaryAccountMasked: string | null;
  ifsc: string | null;
  utr: string | null;
  failureReason: string | null;
  requestedAt: string;
  completedAt: string | null;
  attempts: number;
}

export interface LoanAccountDto {
  id: string;
  loanAccountNumber: string;
  applicationId: string;
  applicationNumber: string;
  customerId: string;
  productCode: string;
  principal: number;
  interestRateAnnual: number;
  tenureMonths: number;
  repaymentType: RepaymentType;
  installmentAmount: number;
  processingFeeDeducted: number;
  netDisbursedAmount: number;
  status: LoanAccountStatus;
  disbursedAt: string | null;
  firstDueDate: string | null;
  maturityDate: string | null;
  disbursement: DisbursementDto | null;
}

export interface InstallmentDto {
  installmentNo: number;
  dueDate: string;
  openingBalance: number;
  principal: number;
  interest: number;
  amount: number;
  closingBalance: number;
  status: 'Due' | 'Paid' | 'Overdue';
}

export interface ScheduleDto {
  loanAccountId: string;
  version: number;
  method: RepaymentType;
  totalPrincipal: number;
  totalInterest: number;
  totalAmount: number;
  generatedAt: string;
  installments: InstallmentDto[];
}
