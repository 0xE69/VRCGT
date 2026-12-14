using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace VRCGroupTools.Services;

/// <summary>One authenticated, length-bounded UTF-8 document. No paths or executable attachments.</summary>
public static class BugReportFile
{
    private const string OwnerKey = "VRCGT.BugReports.1";
    private const int WrappedLength = 384; // RSA-3072
    private const int HeaderLength = 8 + 32 + WrappedLength;
    private const int PayloadOffset = HeaderLength + 12 + 16;
    public const int MaxBytes = 4 * 1024 * 1024;
    private static ReadOnlySpan<byte> Magic => "VRCGTR01"u8;
    private static readonly UTF8Encoding Encoding = new(false, true);

    private static byte[] Recipient()
    {
        using var resource = typeof(BugReportFile).Assembly.GetManifestResourceStream("VRCGT.ReportRecipient")
            ?? throw new InvalidDataException("Missing report recipient.");
        using var bytes = new MemoryStream();
        resource.CopyTo(bytes);
        return bytes.ToArray();
    }

    public static string Fingerprint => Convert.ToHexString(SHA256.HashData(Recipient()));

    private static RSACng OpenOwnerKey()
    {
        using var key = CngKey.Open(OwnerKey, CngProvider.MicrosoftSoftwareKeyStorageProvider);
        var rsa = new RSACng(key);
        if (rsa.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(Recipient())) return rsa;
        rsa.Dispose();
        throw new CryptographicException("This profile has a different report key.");
    }

    public static bool CanOpen
    {
        get
        {
            try
            {
                if (!CngKey.Exists(OwnerKey, CngProvider.MicrosoftSoftwareKeyStorageProvider)) return false;
                using var key = OpenOwnerKey();
                return true;
            }
            catch (Exception ex) when (ex is CryptographicException or UnauthorizedAccessException) { return false; }
        }
    }

    public static void Save(string path, string reviewed)
    {
        using var recipient = RSA.Create();
        var spki = Recipient();
        recipient.ImportSubjectPublicKeyInfo(spki, out var used);
        if (used != spki.Length) throw new InvalidDataException("Invalid recipient.");
        var encrypted = Encrypt(reviewed, recipient);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(encrypted);
        output.Flush(true);
    }

    public static string Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length <= PayloadOffset || file.Length > PayloadOffset + MaxBytes)
            throw new InvalidDataException("Invalid report size.");
        byte[] bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        using var key = OpenOwnerKey();
        return Decrypt(bytes, key);
    }

    public static byte[] Encrypt(string text, RSA recipient)
    {
        if (recipient.KeySize != 3072 || Encoding.GetByteCount(text) is 0 or > MaxBytes)
            throw new InvalidDataException("Invalid report size or recipient.");
        byte[] clear = Encoding.GetBytes(text);
        byte[] key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var file = new byte[PayloadOffset + clear.Length];
            Magic.CopyTo(file);
            SHA256.HashData(recipient.ExportSubjectPublicKeyInfo()).CopyTo(file, Magic.Length);
            recipient.Encrypt(key, RSAEncryptionPadding.OaepSHA256).CopyTo(file, 40);
            var nonce = file.AsSpan(HeaderLength, 12);
            RandomNumberGenerator.Fill(nonce);
            using var cipher = new AesGcm(key, 16);
            cipher.Encrypt(nonce, clear, file.AsSpan(PayloadOffset), file.AsSpan(HeaderLength + 12, 16), file.AsSpan(0, HeaderLength));
            return file;
        }
        finally { CryptographicOperations.ZeroMemory(clear); CryptographicOperations.ZeroMemory(key); }
    }

    public static string Decrypt(ReadOnlySpan<byte> file, RSA owner)
    {
        if (file.Length <= PayloadOffset || file.Length > PayloadOffset + MaxBytes || !file.StartsWith(Magic) ||
            !file.Slice(8, 32).SequenceEqual(SHA256.HashData(owner.ExportSubjectPublicKeyInfo())))
            throw new InvalidDataException("Invalid report or wrong recipient.");
        var key = owner.Decrypt(file.Slice(40, WrappedLength), RSAEncryptionPadding.OaepSHA256);
        var clear = new byte[file.Length - PayloadOffset];
        try
        {
            using var cipher = new AesGcm(key, 16);
            cipher.Decrypt(file.Slice(HeaderLength, 12), file[PayloadOffset..], file.Slice(HeaderLength + 12, 16), clear, file[..HeaderLength]);
            return Encoding.GetString(clear);
        }
        finally { CryptographicOperations.ZeroMemory(clear); CryptographicOperations.ZeroMemory(key); }
    }
}
