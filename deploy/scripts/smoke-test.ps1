<#
.SYNOPSIS
  End-to-end test of the loan workflow through the API gateway.

.PARAMETER Scenario
  Happy             register -> KYC -> apply -> officer recommends -> manager approves -> accept -> disbursed + EMI schedule
  KycReject         PAN ending in Z fails verification -> application Rejected
  DisbursementFail  bank account ending in 999 is rejected by the bank -> saga compensates -> Cancelled, exposure released

.EXAMPLE
  ./deploy/scripts/smoke-test.ps1
  ./deploy/scripts/smoke-test.ps1 -Scenario DisbursementFail
#>
param(
    [ValidateSet('Happy', 'KycReject', 'DisbursementFail')] [string] $Scenario = 'Happy',
    [string] $Gateway = 'http://localhost:5000'
)
$ErrorActionPreference = 'Stop'
$api = "$Gateway/api/v1"

function Call($method, $path, $token, $body) {
    $headers = @{}
    if ($token) { $headers.Authorization = "Bearer $token" }
    $params = @{ Method = $method; Uri = "$api$path"; Headers = $headers; ContentType = 'application/json' }
    if ($null -ne $body) { $params.Body = ($body | ConvertTo-Json -Depth 10) }
    try { Invoke-RestMethod @params }
    catch {
        $detail = $_.ErrorDetails.Message
        throw "$method $path failed: $($_.Exception.Message) $detail"
    }
}

function Login($email, $password) { (Call POST '/auth/login' $null @{ email = $email; password = $password }).accessToken }

function WaitFor($what, [scriptblock] $probe, $timeoutSec = 60) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        try { $r = & $probe; if ($r) { return $r } } catch { }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out waiting for: $what"
}

function Step($text) { Write-Host "`n>> $text" -ForegroundColor Cyan }
function Ok($text) { Write-Host "  OK $text" -ForegroundColor Green }

$rand = Get-Random -Minimum 10000000 -Maximum 99999999
$letters = -join ((65..90) | Get-Random -Count 3 | ForEach-Object { [char]$_ })
$panSuffix = if ($Scenario -eq 'KycReject') { 'Z' } else { 'F' }
$pan = "$($letters.Substring(0,2))$($letters[2])P$([char](65 + (Get-Random -Maximum 26)))$((Get-Random -Minimum 1000 -Maximum 9999))$panSuffix"
$account = if ($Scenario -eq 'DisbursementFail') { "50100${rand}999" } else { "50100${rand}123" }
$email = "cust$rand@example.com"

Step "Register and sign in a customer ($email)"
Call POST '/auth/register' $null @{ fullName = 'Ravi Kumar Sharma'; email = $email; mobile = "9$rand$(Get-Random -Maximum 10)"; password = 'Customer@123' } | Out-Null
$cust = Login $email 'Customer@123'
Ok 'registered + JWT issued'

Step 'Wait for the customer profile (UserRegistered -> Customers via RabbitMQ)'
$me = WaitFor 'customer profile' { Call GET '/customers/me' $cust }
Ok "customer $($me.customerNumber)"

Step 'Complete profile, KYC details and bank account'
Call PUT '/customers/me/profile' $cust @{
    firstName = 'Ravi'; middleName = 'Kumar'; lastName = 'Sharma'; dateOfBirth = '1990-04-15'; gender = 'Male'; occupationType = 'Salaried'
    line1 = '12 MG Road'; city = 'Bengaluru'; district = 'Bengaluru Urban'; stateCode = 'KA'; pincode = '560001'
} | Out-Null
Call POST '/customers/me/kyc' $cust @{ pan = $pan; aadhaarNumber = "5$rand" + '123'; consentKyc = $true; consentBureau = $true; consentCommunication = $true } | Out-Null
$bank = Call POST '/customers/me/bank-accounts' $cust @{ accountHolderName = 'Ravi Kumar Sharma'; accountNumber = $account; ifsc = 'HDFC0001234'; bankName = 'HDFC Bank' }
Ok "PAN $($pan.Substring(0,5))XXXX$($pan[-1]), bank a/c ...$($account.Substring($account.Length-4)) $($bank.verificationStatus)"

Step 'Create and submit a Personal Loan application (Rs 3,00,000 / 36 months)'
$app = Call POST '/loans/applications' $cust @{
    productCode = 'PL'; amount = 300000; tenureMonths = 36; repaymentType = 'Emi'; purpose = 'Home renovation'
    applicant = @{ employmentType = 'Salaried'; employerName = 'Infosys Ltd'; monthlyIncome = 95000; monthlyObligations = 8000; residenceType = 'Rented'; yearsAtResidence = 3 }
}
$id = $app.summary.id
Call POST "/loans/applications/$id/submit" $cust | Out-Null
Ok "$($app.summary.applicationNumber) submitted"

function Status { (Call GET "/loans/applications/$id" $cust).summary.status }

if ($Scenario -eq 'KycReject') {
    Step 'Expect KYC rejection'
    WaitFor 'Rejected' { (Status) -eq 'Rejected' } | Out-Null
    $d = Call GET "/loans/applications/$id" $cust
    Ok "Rejected: $($d.summary.statusReason)"
    return
}

Step 'KYC + credit assessment run asynchronously'
WaitFor 'UnderReview' { (Status) -eq 'UnderReview' } | Out-Null
$d = Call GET "/loans/applications/$id" $cust
Ok "UnderReview - risk grade $($d.summary.riskGrade), eligible Rs $($d.eligibleAmount)"

Step 'Loan Officer recommends'
$officer = Login 'officer@nbfc.local' 'Officer@12345'
$task = WaitFor 'officer task' { (Call GET '/credit/review-tasks?stage=OfficerReview' $officer).items | Where-Object applicationId -eq $id }
Call POST "/credit/review-tasks/$($task.id)/claim" $officer | Out-Null
Call POST "/credit/review-tasks/$($task.id)/recommend" $officer @{ recommend = $true; remarks = 'Stable salaried income, clean bureau.' } | Out-Null
Ok 'recommended'

Step 'Credit Manager approves (maker-checker: a different user)'
$manager = Login 'manager@nbfc.local' 'Manager@12345'
$task2 = WaitFor 'approval task' { (Call GET '/credit/review-tasks?stage=CreditApproval' $manager).items | Where-Object applicationId -eq $id }
$detail = Call GET "/credit/review-tasks/$($task2.id)" $manager
Call POST "/credit/review-tasks/$($task2.id)/decision" $manager @{ approve = $true; amount = [math]::Min(300000, $detail.assessment.eligibleAmount); remarks = 'Approved within policy.' } | Out-Null
Ok "approved at $($detail.assessment.recommendedRate)% (grade $($detail.assessment.riskGrade))"

Step 'Sanction issued with Key Fact Statement'
WaitFor 'Sanctioned' { (Status) -eq 'Sanctioned' } | Out-Null
$s = (Call GET "/loans/applications/$id" $cust).sanction
Ok "$($s.sanctionNumber): Rs $($s.sanctionedAmount) @ $($s.interestRateAnnual)% - EMI Rs $($s.installmentAmount), APR $($s.apr)%, net disbursal Rs $($s.netDisbursalAmount)"

Step 'Customer accepts the sanction -> disbursement'
Call POST "/loans/applications/$id/sanction/accept" $cust | Out-Null

if ($Scenario -eq 'DisbursementFail') {
    WaitFor 'Cancelled' { (Status) -eq 'Cancelled' } | Out-Null
    $d = Call GET "/loans/applications/$id" $cust
    Ok "Cancelled: $($d.summary.statusReason)"
    $exp = WaitFor 'exposure released' { $e = Call GET "/credit/exposure/$($me.id)" $manager; if ($e.reservedAmount -eq 0) { $e } }
    Ok "compensation done - workflow $($d.workflowState), reserved exposure Rs $($exp.reservedAmount)"
    return
}

WaitFor 'Disbursed' { (Status) -eq 'Disbursed' } 90 | Out-Null
$acct = Call GET "/disbursements/loan-accounts/by-application/$id" $cust
Ok "$($acct.loanAccountNumber) - Rs $($acct.disbursement.amount) via $($acct.disbursement.mode), UTR $($acct.disbursement.utr)"

$schedule = Call GET "/disbursements/loan-accounts/$($acct.id)/schedule" $cust
Ok "EMI schedule: $($schedule.installments.Count) instalments, total interest Rs $($schedule.totalInterest)"
$schedule.installments | Select-Object -First 3 | Format-Table installmentNo, dueDate, principal, interest, amount, closingBalance | Out-String | Write-Host

Step 'Customer notifications'
(Call GET '/notifications' $cust).items | Select-Object -First 6 | ForEach-Object { Write-Host "  - $($_.title)" }
Write-Host "`nAll good." -ForegroundColor Green
