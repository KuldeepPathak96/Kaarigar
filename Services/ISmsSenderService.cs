namespace Kaarigar.Services;

/// <summary>
/// Thin abstraction over outbound SMS, mirroring IEmailSenderService. Swap
/// the implementation for MSG91 / Twilio / Gupshup / etc. without touching
/// AuthService or LoginOtpDao.
/// </summary>
public interface ISmsSenderService
{
    /// <summary>Generic text SMS (free-form message).</summary>
    Task SendAsync(string toContactNbr, string message);

    /// <summary>
    /// Sends a one-time password. <paramref name="otpCd"/> is the bare code
    /// (needed by gateways whose OTP route takes only the digits and applies
    /// its own pre-approved template); <paramref name="message"/> is the full
    /// human-readable text for gateways that send custom/DLT-template text.
    /// Throws if the gateway rejects the request, so callers can tell the
    /// user it failed instead of silently pretending it was sent.
    /// </summary>
    Task SendOtpAsync(string toContactNbr, string otpCd, string message);
}
