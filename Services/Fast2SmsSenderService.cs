using System.Net.Http.Json;
using System.Text.Json;

namespace Kaarigar.Services;

/// <summary>
/// Fast2SMS implementation of <see cref="ISmsSenderService"/>.
///
/// Config (appsettings.json / environment variables / user-secrets):
///   "Fast2Sms": {
///     "ApiKey": "",          // NEVER commit — set as env var Fast2Sms__ApiKey on the server
///     "Route": "otp",        // "otp" (default, no DLT needed) | "dlt" (DLT-approved template)
///     "SenderId": "",        // dlt route only — your DLT-registered header, e.g. KAARGR
///     "DltTemplateId": ""    // dlt route only — the Fast2SMS message/template id
///   }
///
/// If ApiKey is empty the OTP is only logged (local development) — nothing is sent.
/// </summary>
public class Fast2SmsSenderService : ISmsSenderService
{
    private const string Endpoint = "https://www.fast2sms.com/dev/bulkV2";

    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly ILogger<Fast2SmsSenderService> _logger;

    public Fast2SmsSenderService(HttpClient http, IConfiguration config, ILogger<Fast2SmsSenderService> logger)
    {
        _http = http;
        _config = config;
        _logger = logger;
    }

    // Free-form SMS is not used by the app yet. Fast2SMS only allows custom text
    // via DLT templates, so route everything through the OTP method's rules.
    public Task SendAsync(string toContactNbr, string message)
        => throw new NotSupportedException("Free-form SMS is not enabled. Use SendOtpAsync (OTP route) or register a DLT template.");

    public async Task SendOtpAsync(string toContactNbr, string otpCd, string message)
    {
        var apiKey = _config["Fast2Sms:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogWarning("[SMS NOT SENT — Fast2Sms:ApiKey not configured] To: {To} | OTP: {Otp}", toContactNbr, otpCd);
            return;
        }

        var route = (_config["Fast2Sms:Route"] ?? "otp").Trim().ToLowerInvariant();

        object body = route == "dlt"
            ? new
            {
                route = "dlt",
                sender_id = _config["Fast2Sms:SenderId"],
                message = _config["Fast2Sms:DltTemplateId"],
                variables_values = otpCd,          // fills the {#var#} in your approved template
                numbers = toContactNbr,
                flash = "0",
            }
            : new
            {
                route = "otp",                      // Fast2SMS applies its own approved OTP template
                variables_values = otpCd,
                numbers = toContactNbr,
                flash = "0",
            };

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("authorization", apiKey);

        using var response = await _http.SendAsync(request);
        var json = await response.Content.ReadAsStringAsync();

        // Fast2SMS answers HTTP 200 even on logical failures — the real result is the
        // "return" flag in the body, e.g. {"return":false,"status_code":412,"message":"Invalid Authentication"}.
        var ok = false;
        string? detail = json;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            ok = root.TryGetProperty("return", out var r) && r.ValueKind == JsonValueKind.True;
            if (root.TryGetProperty("message", out var m))
                detail = m.ToString();
        }
        catch (JsonException) { /* non-JSON body — keep raw text in detail */ }

        if (!response.IsSuccessStatusCode || !ok)
        {
            _logger.LogError("Fast2SMS rejected OTP to {To}: HTTP {Status} — {Detail}", toContactNbr, (int)response.StatusCode, detail);
            throw new InvalidOperationException($"Fast2SMS error: {detail}");
        }

        _logger.LogInformation("Fast2SMS OTP accepted for {To}", toContactNbr);
    }
}
