
using System.Net.Http.Json;
using System.Text.Json;

namespace Kaarigar.Services;

public class Fast2SmsSenderService : ISmsSenderService
{
    private const string Endpoint =
        "https://www.fast2sms.com/dev/otp/send";

    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly ILogger<Fast2SmsSenderService> _logger;

    public Fast2SmsSenderService(
        HttpClient http,
        IConfiguration config,
        ILogger<Fast2SmsSenderService> logger)
    {
        _http = http;
        _config = config;
        _logger = logger;
    }

    public Task SendAsync(string toContactNbr, string message)
    {
        throw new NotSupportedException(
            "Use SendOtpAsync for Smart OTP.");
    }

    public async Task SendOtpAsync(
        string toContactNbr,
        string otpCd,
        string message)
    {
        var apiKey = _config["Fast2Sms:ApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogWarning(
                "Fast2SMS API key not configured. OTP not sent to {To}",
                toContactNbr);

            return;
        }

        var otpId = _config["Fast2Sms:OtpId"];

        if (string.IsNullOrWhiteSpace(otpId))
        {
            throw new InvalidOperationException(
                "Fast2SMS OTP ID is not configured.");
        }

        var body = new
        {
            mobile = toContactNbr,
            otp_id = otpId,
            otp_expiry = int.TryParse(
                _config["Fast2Sms:OtpExpiry"], out var expiry)
                    ? expiry : 15,
            otp_length = int.TryParse(
                _config["Fast2Sms:OtpLength"], out var length)
                    ? length : 6,
            otp = otpCd
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(body)
        };

        request.Headers.TryAddWithoutValidation(
            "authorization", apiKey);

        using var response = await _http.SendAsync(request);

        var json = await response.Content.ReadAsStringAsync();

        var ok = false;
        string? detail = json;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            ok = root.TryGetProperty("return", out var r)
                 && r.ValueKind == JsonValueKind.True;

            if (root.TryGetProperty("message", out var m))
                detail = m.ToString();
        }
        catch (JsonException)
        {
            // Keep raw response
        }

        if (!response.IsSuccessStatusCode || !ok)
        {
            _logger.LogError(
                "Fast2SMS Smart OTP rejected for {To}: {Detail}",
                toContactNbr, detail);

            throw new InvalidOperationException(
                $"Fast2SMS Smart OTP error: {detail}");
        }

        _logger.LogInformation(
            "Fast2SMS Smart OTP accepted for {To}",
            toContactNbr);
    }
}
