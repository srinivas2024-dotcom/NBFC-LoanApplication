<#
.SYNOPSIS
  Creates an EF Core migration for one or all services inside a Linux .NET SDK container.

.DESCRIPTION
  Runs `dotnet ef` in mcr.microsoft.com/dotnet/sdk:10.0 against a clean copy of the repo (no Windows bin/obj),
  then copies only the generated Migrations folder back. Useful where Windows Smart App Control blocks
  freshly built, unsigned assemblies from loading on the host.

.EXAMPLE
  ./deploy/scripts/add-migration.ps1 -Name InitialCreate                 # every service without migrations
  ./deploy/scripts/add-migration.ps1 -Name AddGoldRate -Service Loans    # one service
#>
param(
    [Parameter(Mandatory)] [string] $Name,
    [ValidateSet('Identity', 'Customers', 'Loans', 'Credit', 'Disbursements', 'Notifications')] [string] $Service
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path

$all = [ordered]@{
    Identity      = @('Nbfc.Identity.Infrastructure.Persistence.NbfcIdentityDbContext', 'Persistence/Migrations')
    Customers     = @('CustomersDbContext', 'Persistence/Migrations')
    Loans         = @('LoansDbContext', 'Persistence/Migrations')
    Credit        = @('CreditDbContext', 'Migrations')
    Disbursements = @('DisbursementsDbContext', 'Migrations')
    Notifications = @('NotificationsDbContext', 'Migrations')
}

$commands = foreach ($svc in $all.Keys) {
    if ($Service -and $svc -ne $Service) { continue }
    $ctx, $dir = $all[$svc]
    $projDir = "src/Services/$svc/Nbfc.$svc.Infrastructure"
    # Without -Service, skip services that already have migrations.
    if (-not $Service -and (Test-Path (Join-Path $repo "$projDir/$dir"))) { continue }
    $proj = "$projDir/Nbfc.$svc.Infrastructure.csproj"
    # bin/obj are not copied into the container, so restore before dotnet-ef reads project metadata.
    "echo '== $svc' && dotnet restore $proj && dotnet dotnet-ef migrations add $Name --project $proj --startup-project $proj --context $ctx --output-dir $dir && mkdir -p /repo/$projDir/$dir && cp -r $projDir/$dir/. /repo/$projDir/$dir/"
}

if (-not $commands) { Write-Host 'Nothing to do: every service already has migrations.'; return }

$script = @(
    'set -e'
    'mkdir -p /work && cd /repo && tar --exclude=bin --exclude=obj --exclude=node_modules --exclude=.git -cf - . | (cd /work && tar xf -)'
    'cd /work && dotnet tool restore'
) + $commands
# Windows PowerShell 5.1 turns native stderr (pull progress, build warnings) into terminating errors under 'Stop'.
$ErrorActionPreference = 'Continue'
docker run --rm -v "${repo}:/repo" mcr.microsoft.com/dotnet/sdk:10.0 bash -c ($script -join "`n")
if ($LASTEXITCODE -ne 0) { throw "dotnet ef failed (exit $LASTEXITCODE)." }
