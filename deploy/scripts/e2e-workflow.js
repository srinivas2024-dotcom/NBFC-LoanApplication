// Full workflow through the shell proxy:
// Application -> KYC -> Credit check -> Underwriting (officer recommend, manager approve) -> Sanction -> Accept -> Disbursement -> EMI schedule.
// Journey A: clean KYC. Journey B: PAN ending 'Y' forces KYC manual review, which an officer approves.
const base = process.env.BASE ?? 'http://localhost:4200/api/v1';
async function call(method, path, { token, body } = {}) {
  const headers = { 'Content-Type': 'application/json' };
  if (token) headers.Authorization = `Bearer ${token}`;
  const res = await fetch(base + path, { method, headers, body: body ? JSON.stringify(body) : undefined });
  const text = await res.text();
  let json = null;
  try { json = JSON.parse(text); } catch { /* empty */ }
  return { status: res.status, json };
}
let failures = 0;
const ok = (label, cond, extra = '') => { if (!cond) failures++; console.log(`${cond ? 'PASS' : 'FAIL'}  ${label} ${extra}`); };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const rnd = (chars, n) => Array.from({ length: n }, () => chars[Math.floor(Math.random() * chars.length)]).join('');
const L = 'ABCDEFGHJKLMNPQRSTUVWX';

async function waitFor(label, fn, pred, timeoutMs = 30000) {
  const start = Date.now();
  let last;
  while (Date.now() - start < timeoutMs) {
    last = await fn();
    if (pred(last)) return last;
    await sleep(750);
  }
  ok(label, false, `(timed out; last=${JSON.stringify(last?.json?.summary?.status ?? last?.status)})`);
  return last;
}

async function login(email, password) {
  const r = await call('POST', '/auth/login', { body: { email, password } });
  if (r.status !== 200) throw new Error(`login ${email}: ${r.status} ${r.json?.title}`);
  return r.json.accessToken;
}

async function onboard(name, panSuffix) {
  const stamp = Date.now().toString().slice(-8);
  const email = `wf${stamp}${rnd('abc', 2)}@example.com`;
  const [first, last] = name.split(' ');
  const reg = await call('POST', '/auth/register', { body: { fullName: name, email, mobile: `7${stamp}${rnd('0123456789', 1)}`.slice(0, 10), password: 'Flow@12345' } });
  ok(`[${name}] register`, reg.status === 201, `(${reg.status} ${reg.json?.title ?? ''})`);
  const token = await login(email, 'Flow@12345');
  await sleep(1500); // UserRegistered -> Customers creates the profile asynchronously

  const prof = await call('PUT', '/customers/me/profile', { token, body: {
    firstName: first, middleName: null, lastName: last, dateOfBirth: '1990-05-15', gender: 'Female', occupationType: 'Salaried',
    line1: '12 MG Road', line2: null, city: 'Bengaluru', district: 'Bengaluru Urban', stateCode: 'KA', pincode: '560001' } });
  ok(`[${name}] profile`, prof.status === 200 && prof.json.profileComplete, `(${prof.status} ${prof.json?.title ?? ''})`);

  const pan = `${rnd(L, 3)}P${rnd(L, 1)}${rnd('0123456789', 4)}${panSuffix}`;
  const kyc = await call('POST', '/customers/me/kyc', { token, body: { pan, aadhaarNumber: `9${rnd('0123456789', 11)}`, consentKyc: true, consentBureau: true, consentCommunication: true } });
  ok(`[${name}] KYC details (PAN ${pan})`, kyc.status === 200 && kyc.json.kycDetailsSubmitted, `(${kyc.status} ${kyc.json?.title ?? ''})`);

  const bank = await call('POST', '/customers/me/bank-accounts', { token, body: { accountHolderName: name, accountNumber: `5010${rnd('123456789', 8)}`, ifsc: 'HDFC0001234', bankName: 'HDFC Bank', accountType: 'Savings' } });
  ok(`[${name}] bank account penny-drop verified`, bank.status === 200 && bank.json.verificationStatus === 'Verified', `(${bank.status} ${bank.json?.verificationStatus ?? bank.json?.title})`);
  return token;
}

async function apply(token, name, product) {
  const created = await call('POST', '/loans/applications', { token, body: {
    productCode: product.code, amount: product.minAmount * 2, tenureMonths: Math.max(product.minTenureMonths, 12), repaymentType: product.repaymentTypes[0],
    purpose: 'Workflow test', applicant: { employmentType: 'Salaried', employerName: 'Acme Ltd', businessName: null, businessVintageMonths: null, gstin: null,
      monthlyIncome: 150000, monthlyObligations: 5000, annualTurnover: null, residenceType: 'Owned', yearsAtResidence: 5 } } });
  ok(`[${name}] create draft`, created.status === 201, `(${created.status} ${created.json?.summary?.applicationNumber ?? created.json?.title})`);
  const id = created.json.summary.id;
  const submit = await call('POST', `/loans/applications/${id}/submit`, { token });
  ok(`[${name}] submit`, submit.status === 200, `(${submit.status} ${submit.json?.summary?.status ?? submit.json?.title})`);
  return id;
}

const get = (token, id) => () => call('GET', `/loans/applications/${id}`, { token });
const statusIs = (...s) => (r) => s.includes(r.json?.summary?.status);

async function underwrite(officer, manager, id, name) {
  const otask = await waitFor(`[${name}] officer task appears`, () => call('GET', '/credit/review-tasks?page=1&pageSize=100', { token: officer }),
    (r) => r.json?.items?.some((t) => t.applicationId === id));
  const ot = otask.json.items.find((t) => t.applicationId === id);
  ok(`[${name}] officer task (grade ${ot?.riskGrade}, ${ot?.outcome})`, !!ot);
  const claim = await call('POST', `/credit/review-tasks/${ot.id}/claim`, { token: officer });
  ok(`[${name}] officer claims`, claim.status === 200, `(${claim.status} ${claim.json?.title ?? ''})`);
  const rec = await call('POST', `/credit/review-tasks/${ot.id}/recommend`, { token: officer, body: { recommend: true, remarks: 'Income verified, recommend approval' } });
  ok(`[${name}] officer recommends`, rec.status === 200, `(${rec.status} ${rec.json?.title ?? ''})`);

  const mtask = await waitFor(`[${name}] manager task appears`, () => call('GET', '/credit/review-tasks?page=1&pageSize=100', { token: manager }),
    (r) => r.json?.items?.some((t) => t.applicationId === id));
  const mt = mtask.json.items.find((t) => t.applicationId === id);
  await call('POST', `/credit/review-tasks/${mt.id}/claim`, { token: manager });
  const dec = await call('POST', `/credit/review-tasks/${mt.id}/decision`, { token: manager, body: { approve: true, amount: null, interestRate: null, tenureMonths: null, conditions: 'Standard NACH mandate', remarks: 'Approved within authority' } });
  ok(`[${name}] manager approves`, dec.status === 200, `(${dec.status} ${dec.json?.title ?? ''})`);
}

async function sanctionToSchedule(token, id, name) {
  const sanctioned = await waitFor(`[${name}] reaches Sanctioned`, get(token, id), statusIs('Sanctioned', 'Rejected', 'Cancelled'));
  ok(`[${name}] Sanctioned`, sanctioned.json?.summary?.status === 'Sanctioned', `(${sanctioned.json?.summary?.status}: ${sanctioned.json?.summary?.statusReason ?? ''})`);
  const s = sanctioned.json?.sanction;
  ok(`[${name}] sanction letter`, !!s, s ? `(${s.sanctionNumber} ₹${s.sanctionedAmount} @ ${s.interestRateAnnual}% EMI ₹${s.installmentAmount})` : '');
  const accept = await call('POST', `/loans/applications/${id}/sanction/accept`, { token });
  ok(`[${name}] customer accepts sanction`, accept.status === 200, `(${accept.status} ${accept.json?.title ?? ''})`);

  const disbursed = await waitFor(`[${name}] reaches Disbursed`, get(token, id), statusIs('Disbursed', 'Cancelled'));
  ok(`[${name}] Disbursed`, disbursed.json?.summary?.status === 'Disbursed', `(${disbursed.json?.summary?.statusReason})`);

  const acct = await call('GET', `/disbursements/loan-accounts/by-application/${id}`, { token });
  ok(`[${name}] loan account`, acct.status === 200 && acct.json.status === 'Active', `(${acct.status} ${acct.json?.loanAccountNumber} ${acct.json?.status} UTR ${acct.json?.disbursement?.utr})`);
  const sched = await call('GET', `/disbursements/loan-accounts/${acct.json?.id}/schedule`, { token });
  const n = sched.json?.installments?.length;
  ok(`[${name}] EMI schedule`, sched.status === 200 && n === acct.json.tenureMonths && sched.json.installments.at(-1).closingBalance === 0,
    `(${sched.status} ${n} installments, first due ${sched.json?.installments?.[0]?.dueDate}, EMI ₹${sched.json?.installments?.[0]?.amount}, total interest ₹${sched.json?.totalInterest})`);
  const mine = await call('GET', '/disbursements/loan-accounts/mine', { token });
  ok(`[${name}] my loan accounts`, mine.status === 200 && mine.json.some((a) => a.applicationId === id));
}

(async () => {
  const products = (await call('GET', '/loans/products')).json;
  const pl = products.find((p) => p.code === 'PL') ?? products.find((p) => p.productType === 'Personal');
  const officer = await login('officer@nbfc.local', 'Officer@12345');
  const manager = await login('manager@nbfc.local', 'Manager@12345');

  // ---- Journey A: straight-through KYC ----
  const a = await onboard('Asha Rao', 'F');
  const idA = await apply(a, 'A', pl);
  const credA = await waitFor('[A] KYC + credit check complete', get(a, idA), statusIs('UnderReview', 'Rejected'));
  ok('[A] UnderReview after KYC + credit', credA.json?.summary?.status === 'UnderReview', `(${credA.json?.summary?.status}: ${credA.json?.summary?.statusReason})`);
  // What the customer sees on the status page: their KYC checks and credit bureau result.
  const myKyc = await call('GET', `/customers/me/kyc/latest?applicationId=${idA}`, { token: a });
  ok('[A] customer sees own KYC checks', myKyc.status === 200 && myKyc.json.status === 'Verified' && myKyc.json.checks.length === 5,
    `(${myKyc.status} ${myKyc.json?.status}: ${myKyc.json?.checks?.map((c) => `${c.checkType}=${c.status}`).join(', ')})`);
  const myCredit = await call('GET', `/credit/my-assessments/${idA}`, { token: a });
  ok('[A] customer sees own credit bureau check', myCredit.status === 200 && myCredit.json.rules.length > 0,
    `(${myCredit.status} ${myCredit.json?.bureau} score ${myCredit.json?.bureauScore}, ${myCredit.json?.outcome}, grade ${myCredit.json?.riskGrade}, ${myCredit.json?.rules?.length} rules)`);
  const staffOnly = await call('GET', `/credit/assessments/${idA}`, { token: a });
  ok('[A] customer still blocked from the staff assessment', staffOnly.status === 403, `(${staffOnly.status})`);
  if (credA.json?.summary?.status === 'UnderReview') {
    await underwrite(officer, manager, idA, 'A');
    await sanctionToSchedule(a, idA, 'A');
  }

  // ---- Journey B: KYC manual review ----
  const b = await onboard('Meera Iyer', 'Y');
  const other = await call('GET', `/credit/my-assessments/${idA}`, { token: b });
  ok("[B] cannot read A's credit check", other.status === 404, `(${other.status})`);
  const idB = await apply(b, 'B', pl);
  const man = await waitFor('[B] KycManualReview', get(b, idB), statusIs('KycManualReview', 'UnderReview', 'Rejected'));
  ok('[B] parked in KycManualReview', man.json?.summary?.status === 'KycManualReview', `(${man.json?.summary?.status})`);
  const bKyc = await call('GET', `/customers/me/kyc/latest?applicationId=${idB}`, { token: b });
  ok('[B] customer sees KYC in manual review', bKyc.status === 200 && bKyc.json.status === 'ManualReview',
    `(${bKyc.status} ${bKyc.json?.checks?.filter((c) => c.status !== 'Passed').map((c) => `${c.checkType}=${c.status}`).join(', ')})`);
  const cases = await call('GET', '/kyc/cases?status=ManualReview&page=1&pageSize=100', { token: officer });
  const kc = cases.json?.items?.find((c) => c.loanApplicationId === idB);
  ok('[B] officer sees KYC case', !!kc, `(${cases.status}, ${kc?.checks?.length} checks)`);
  if (kc) {
    const d = await call('POST', `/kyc/cases/${kc.id}/decision`, { token: officer, body: { approve: true, reason: 'Name variation verified against Aadhaar' } });
    ok('[B] officer approves KYC', d.status === 200 && d.json.status === 'Verified', `(${d.status} ${d.json?.status ?? d.json?.title})`);
    const credB = await waitFor('[B] credit check after manual KYC', get(b, idB), statusIs('UnderReview', 'Rejected'));
    ok('[B] UnderReview after manual KYC', credB.json?.summary?.status === 'UnderReview', `(${credB.json?.summary?.status}: ${credB.json?.summary?.statusReason})`);
    if (credB.json?.summary?.status === 'UnderReview') {
      await underwrite(officer, manager, idB, 'B');
      await sanctionToSchedule(b, idB, 'B');
    }
  }
  console.log(failures ? `\n${failures} FAILED` : '\nALL PASSED');
})().catch((e) => { console.error(e); process.exit(1); });
