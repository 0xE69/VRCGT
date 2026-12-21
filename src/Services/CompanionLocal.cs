using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace VRCGroupTools.Services;

public static class CompanionLocal
{
    // Commit only complete UTF-8 lines so the next poll can reread a split URL.
    public static (long Offset, bool Clear, string Text) ReadRoomMedia(Stream stream, long offset, bool reset)
    {
        const int limit = 256000;
        reset |= offset > stream.Length || stream.Length - offset > limit;
        long start = reset ? Math.Max(0, stream.Length - limit) : offset;
        stream.Position = start;
        var buffer = new byte[(int)Math.Clamp(stream.Length - start, 0, limit)];
        var count = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        var end = Array.LastIndexOf(buffer, (byte)'\n', count - 1, count) + 1;
        var text = Encoding.UTF8.GetString(buffer, 0, end);
        var join = Math.Max(text.LastIndexOf("[Behaviour] OnJoinedRoom", StringComparison.Ordinal),
            text.LastIndexOf("[Behaviour] Successfully joined room", StringComparison.Ordinal));
        return (start + end, reset || join >= 0, join >= 0 ? text[join..] : reset ? "" : text);
    }

    private static byte[] AppList(IEnumerable<string> paths,string account) =>
        Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new {account,paths}));
    public static string Approval(IEnumerable<string> paths,string account) =>
        Convert.ToBase64String(ProtectedData.Protect(AppList(paths,account),null,DataProtectionScope.CurrentUser));
    public static bool Approved(IEnumerable<string> paths,string account,string proof)
    {
        try { return ProtectedData.Unprotect(Convert.FromBase64String(proof),null,DataProtectionScope.CurrentUser).SequenceEqual(AppList(paths,account)); }
        catch {return false;}
    }
    public static bool LocalExe(string path)=> Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") &&
        Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase) &&
        new DriveInfo(Path.GetPathRoot(path)!).DriveType==DriveType.Fixed && File.Exists(path);
    public static void Photo(string source,string target,string id,string name)
    {
        if(CompanionLibrary.Id(id)!=id || !id.StartsWith("wrld_"))throw new InvalidDataException();
        using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
        Span<byte> header=stackalloc byte[33];input.ReadExactly(header);
        if(!header[..8].SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) || !header[8..16].SequenceEqual("\0\0\0\rIHDR"u8))throw new InvalidDataException();
        Span<byte> end=stackalloc byte[12];input.Seek(-12,SeekOrigin.End);input.ReadExactly(end);
        if(!end[4..8].SequenceEqual("IEND"u8))throw new InvalidDataException();
        input.Position=33;
        var chunk=Encoding.UTF8.GetBytes("iTXtDescription\0\0\0\0\0"+name.Replace("\0","")+" · https://vrchat.com/home/world/"+id);
        uint crc=uint.MaxValue;
        foreach(var b in chunk)
        {
            crc^=b;
            for(int i=0;i<8;i++)crc=(crc&1)==1?(crc>>1)^0xedb88320u:crc>>1;
        }
        using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        output.Write(header);Span<byte> word=stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word,chunk.Length-4);output.Write(word);output.Write(chunk);
        BinaryPrimitives.WriteUInt32BigEndian(word,~crc);output.Write(word);input.CopyTo(output);
    }
    public static IEnumerable<string> Videos(string text)
    {
        foreach(var line in text.Split('\n'))
        {
            if(!line.Contains("video",StringComparison.OrdinalIgnoreCase) && !line.Contains("yt-dlp",StringComparison.OrdinalIgnoreCase))continue;
            var match=Regex.Match(line,@"https?://[^\s""'<>]+",RegexOptions.IgnoreCase);
            if(!Uri.TryCreate(match.Value,UriKind.Absolute,out var uri) || uri.UserInfo!="" || uri.IsLoopback)continue;
            yield return uri.AbsoluteUri;
        }
    }
}
