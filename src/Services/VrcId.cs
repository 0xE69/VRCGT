using System.Text.RegularExpressions;

namespace VRCGroupTools.Services;

public static class VrcId
{
    public static bool Is(string? value, string prefix) => Regex.IsMatch(value ?? "", @"\A" + prefix + @"_[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12}\z");
}
