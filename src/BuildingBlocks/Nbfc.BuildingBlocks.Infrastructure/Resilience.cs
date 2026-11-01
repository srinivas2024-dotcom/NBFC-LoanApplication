using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Polly;

namespace Nbfc.BuildingBlocks.Infrastructure;

public sealed class ServiceAuthOptions
{
    public string TokenEndpoint { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
}

/// <summary>Client-credentials token for service-to-service calls, cached until shortly before expiry.</summary>
internal sealed class ServiceTokenProvider(IHttpClientFactory httpClientFactory, IOptions<ServiceAuthOptions> options, TimeProvider clock)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string> GetAsync(CancellationToken ct)
    {
        if (_token is not null && clock.GetUtcNow() < _expiresAt) return _token;
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is not null && clock.GetUtcNow() < _expiresAt) return _token;
            var o = options.Value;
            var client = httpClientFactory.CreateClient(nameof(ServiceTokenProvider));
            using var response = await client.PostAsJsonAsync(o.TokenEndpoint, new { o.ClientId, o.ClientSecret }, ct);
            response.EnsureSuccessStatusCode();
            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(ct)
                        ?? throw new InvalidOperationException("Empty token response.");
            _token = token.AccessToken;
            _expiresAt = clock.GetUtcNow().AddSeconds(token.ExpiresIn - 60);
            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    private sealed record TokenResponse(string AccessToken, int ExpiresIn);
}

internal sealed class ServiceTokenHandler(ServiceTokenProvider tokens) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetAsync(cancellationToken));
        return await base.SendAsync(request, cancellationToken);
    }
}

public static class ResilienceExtensions
{
    /// <summary>
    /// Typed HttpClient for calling another NBFC service: service token + standard Polly pipeline
    /// (total timeout → retry with jittered backoff → circuit breaker → per-attempt timeout).
    /// </summary>
    public static IHttpClientBuilder AddInternalServiceClient<TClient, TImplementation>(
        this IServiceCollection services, IConfiguration configuration, string baseAddressKey)
        where TClient : class
        where TImplementation : class, TClient
    {
        services.AddOptions<ServiceAuthOptions>().Bind(configuration.GetSection("ServiceAuth"));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ServiceTokenProvider>();
        services.TryAddTransient<ServiceTokenHandler>();
        services.AddHttpClient(nameof(ServiceTokenProvider)).AddStandardResilienceHandler();

        var baseAddress = configuration[baseAddressKey] ?? throw new InvalidOperationException($"{baseAddressKey} is not configured.");
        var builder = services.AddHttpClient<TClient, TImplementation>(c => c.BaseAddress = new Uri(baseAddress))
            .AddHttpMessageHandler<ServiceTokenHandler>();
        builder.AddStandardResilienceHandler();
        return builder;
    }

    /// <summary>
    /// Polly pipeline for calls to external providers (bureau, KYC, bank, SMS) that are not plain HttpClients:
    /// timeout per attempt, 3 retries with exponential backoff + jitter, circuit breaker.
    /// </summary>
    public static IServiceCollection AddProviderResilience(this IServiceCollection services, string name)
    {
        services.AddResiliencePipeline(name, b => b
            .AddRetry(new()
            {
                MaxRetryAttempts = 3,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = TimeSpan.FromMilliseconds(300),
                ShouldHandle = new PredicateBuilder().Handle<TimeoutException>().Handle<HttpRequestException>()
                    .Handle<Polly.Timeout.TimeoutRejectedException>(),
            })
            .AddCircuitBreaker(new()
            {
                FailureRatio = 0.5,
                MinimumThroughput = 5,
                SamplingDuration = TimeSpan.FromSeconds(30),
                BreakDuration = TimeSpan.FromSeconds(15),
            })
            .AddTimeout(TimeSpan.FromSeconds(5)));
        return services;
    }
}
