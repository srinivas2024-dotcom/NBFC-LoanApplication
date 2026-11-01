using System.Security.Cryptography;
using System.Text;
using Nbfc.Customers.Application;
using Nbfc.Customers.Domain;
using Polly;
using Polly.Registry;

namespace Nbfc.Customers.Infrastructure.Providers;

/// <summary>
/// Deterministic stand-in for PAN (Protean), Aadhaar OKYC and CKYC (CERSAI) APIs, called through the
/// "kyc-provider" Polly pipeline exactly as a real HTTP adapter would be. Test hooks by PAN suffix:
/// ...Z → PAN not found (reject), ...Y → partial name match (manual review), anything else → pass.
/// </summary>
internal sealed class MockKycProvider(ResiliencePipelineProvider<string> pipelines) : IKycProvider
{
    private readonly ResiliencePipeline _pipeline = pipelines.GetPipeline("kyc-provider");

    public Task<CheckOutcome> VerifyPanAsync(string pan, string fullName, DateOnly dateOfBirth, CancellationToken ct) =>
        Call(() => pan[^1] switch
        {
            'Z' => new CheckOutcome(CheckStatus.Failed, "protean-mock", Ref("PAN", pan), null, "PAN not found in ITD records"),
            'Y' => new CheckOutcome(CheckStatus.Passed, "protean-mock", Ref("PAN", pan), 0.65m, "PAN active"),
            _ => new CheckOutcome(CheckStatus.Passed, "protean-mock", Ref("PAN", pan), 0.95m, "PAN active, individual"),
        }, ct);

    public Task<CheckOutcome> VerifyAadhaarAsync(string vaultReference, string fullName, CancellationToken ct) =>
        Call(() => new CheckOutcome(CheckStatus.Passed, "uidai-okyc-mock", Ref("AAD", vaultReference), 0.92m, "Offline e-KYC XML verified"), ct);

    public Task<CheckOutcome> SearchCkycAsync(string pan, CancellationToken ct) =>
        Call(() => new CheckOutcome(CheckStatus.Passed, "cersai-mock", $"CKYC{Digits(pan, 14)}", null, "CKYC record found"), ct);

    private async Task<CheckOutcome> Call(Func<CheckOutcome> respond, CancellationToken ct) =>
        await _pipeline.ExecuteAsync(async token =>
        {
            await Task.Delay(50, token); // network latency stand-in
            return respond();
        }, ct);

    private static string Ref(string prefix, string value) => $"{prefix}-{Digits(value, 10)}";

    internal static string Digits(string value, int length)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        var sb = new StringBuilder();
        foreach (var b in hash)
        {
            sb.Append(b % 10);
            if (sb.Length == length) break;
        }
        return sb.ToString();
    }
}

/// <summary>Stand-in for an Aadhaar Data Vault: returns a reference token, the number itself is never persisted.</summary>
internal sealed class MockAadhaarVault : IAadhaarVault
{
    public Task<string> StoreAsync(string aadhaarNumber, CancellationToken ct) =>
        Task.FromResult($"ADV-{MockKycProvider.Digits("aadhaar:" + aadhaarNumber, 16)}");
}

/// <summary>₹1 penny-drop stand-in. Account numbers ending in 000 fail ("account does not exist").</summary>
internal sealed class MockPennyDropProvider(ResiliencePipelineProvider<string> pipelines) : IPennyDropProvider
{
    private readonly ResiliencePipeline _pipeline = pipelines.GetPipeline("kyc-provider");

    public async Task<PennyDropResult> VerifyAsync(string accountNumber, string ifsc, string declaredHolderName, CancellationToken ct) =>
        await _pipeline.ExecuteAsync(async token =>
        {
            await Task.Delay(50, token);
            var reference = $"PD-{MockKycProvider.Digits(accountNumber + ifsc, 12)}";
            return accountNumber.EndsWith("000", StringComparison.Ordinal)
                ? new PennyDropResult(false, null, reference, "Account does not exist")
                : new PennyDropResult(true, declaredHolderName.ToUpperInvariant(), reference, null);
        }, ct);
}
