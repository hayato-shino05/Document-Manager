using System.Net.Http.Json;
using StudyDocumentManager.Core.Analytics;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;

namespace StudyDocumentManager.Services;

public sealed class AnalyticsService : IAnalyticsService
{
    private const string CapturePath = "/api/events";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    internal static readonly HashSet<string> AllowedEventNames = new(StringComparer.Ordinal)
    {
        "app_opened",
        "session_started",
        "batch_import_completed"
    };

    private readonly HttpClient _httpClient;
    private readonly IInstallationIdentityService _installationIdentityService;
    private readonly IPlatformInfo _platformInfo;
    private readonly ILog? _log;
    private int _failedCaptureCount;

    public AnalyticsService(
        HttpClient httpClient,
        IInstallationIdentityService installationIdentityService,
        IPlatformInfo platformInfo,
        ILog? log = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _installationIdentityService = installationIdentityService ?? throw new ArgumentNullException(nameof(installationIdentityService));
        _platformInfo = platformInfo ?? throw new ArgumentNullException(nameof(platformInfo));
        _log = log;
    }

    /// <summary>
    /// Number of captures that did not complete successfully. Telemetry failures stay
    /// invisible to the user by design, so this counter is the only local evidence
    /// that the pipeline is broken (SYS-11).
    /// </summary>
    public int FailedCaptureCount => Volatile.Read(ref _failedCaptureCount);

    public async Task CaptureAsync(string eventName, CancellationToken cancellationToken = default)
    {
        if (!AllowedEventNames.Contains(eventName))
            return;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var analyticsEvent = new AnalyticsEvent(
                _installationIdentityService.GetInstallationId(),
                eventName,
                AppVersion.Current,
                _platformInfo.AnalyticsPlatform,
                DateTimeOffset.UtcNow);

            using var requestCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            requestCancellationTokenSource.CancelAfter(RequestTimeout);

            using var response = await _httpClient.PostAsJsonAsync(
                CapturePath,
                analyticsEvent,
                requestCancellationTokenSource.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                RecordFailure(eventName, $"endpoint returned {(int)response.StatusCode} {response.StatusCode}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            RecordFailure(eventName, "request timed out");
        }
        catch (HttpRequestException ex)
        {
            RecordFailure(eventName, $"transport failure: {ex.GetType().Name}");
        }
        catch (InvalidOperationException ex)
        {
            RecordFailure(eventName, $"invalid operation: {ex.GetType().Name}");
        }
        catch (IOException ex)
        {
            RecordFailure(eventName, $"I/O failure: {ex.GetType().Name}");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            RecordFailure(eventName, "unexpected failure");
        }
    }

    private void RecordFailure(string eventName, string reason)
    {
        Interlocked.Increment(ref _failedCaptureCount);
        _log?.Warning($"Analytics capture failed. Event={eventName}; Reason={reason}");
    }
}
