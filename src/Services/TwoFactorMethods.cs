namespace VRCGroupTools.Services;

public static class TwoFactorMethods
{
    // VRChat advertises emailOtp, while its verification URL uses emailotp.
    public static string? Normalize(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        "emailotp" => "emailotp",
        "totp" => "totp",
        "otp" => "otp",
        _ => null
    };
    public static List<string> Supported(IEnumerable<string> types) => types.Select(Normalize)
        .Where(type => type != null).Select(type => type!).Distinct(StringComparer.Ordinal).ToList();
    public static string Label(string type) => Normalize(type) switch
    {
        "emailotp" => "Email code",
        "totp" => "Authenticator app",
        "otp" => "Recovery code",
        _ => "Unsupported method"
    };
}
