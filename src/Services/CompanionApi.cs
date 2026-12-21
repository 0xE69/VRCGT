using System.Net.Http;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VRCGroupTools.Services;

public partial class VRChatApiService
{
    private DateTimeOffset _socialRetry;
    internal async Task<JToken> SocialAsync(string path, Func<bool> valid, HttpMethod? method=null, object? body=null)
    {
        if (_socialRetry>DateTimeOffset.UtcNow) throw new InvalidOperationException("VRChat requested a pause until "+_socialRetry.ToLocalTime().ToString("t"));
        await RateLimitAsync();
        if(!IsLoggedIn || !valid()) throw new OperationCanceledException();
        using var request=new HttpRequestMessage(method??HttpMethod.Get,path);
        if(body is HttpContent upload) request.Content=upload;
        else if(body!=null) request.Content=new StringContent(JsonConvert.SerializeObject(body),Encoding.UTF8,"application/json");
        using var response=await _httpClient.SendAsync(request);
        if(!valid()) throw new OperationCanceledException();
        if((int)response.StatusCode==429)
        {
            var retry=response.Headers.RetryAfter;
            _socialRetry=retry?.Date??DateTimeOffset.UtcNow+(retry?.Delta??TimeSpan.FromMinutes(5));
        }
        if(!response.IsSuccessStatusCode) throw new InvalidOperationException($"VRChat returned HTTP {(int)response.StatusCode}. Refresh before trying again.");
        var content=await response.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(content)?new JObject():JToken.Parse(content);
    }
    public async Task<string> UploadCompanionImageAsync(byte[] png,Func<bool> valid)
    {
        if(png.Length>10_000_000 || !png.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}))
            throw new InvalidOperationException("Choose a PNG smaller than 10 MB.");
        using var form=new MultipartFormDataContent();
        var image=new ByteArrayContent(png);
        image.Headers.ContentType=new("image/png");
        form.Add(image,"file","cover.png");form.Add(new StringContent("gallery"),"tag");
        var item=await SocialAsync("file/image",valid,HttpMethod.Post,form);
        var id=(string?)item["id"];
        var version=(item["versions"] as JArray)?.LastOrDefault();
        if(id==null || !id.StartsWith("file_") || !Guid.TryParseExact(id[5..],"D",out _) ||
            (string?)item["ownerId"]!=CurrentUserId || version?["version"]?.Value<int>() is not int number || number<1)
            throw new InvalidOperationException("Check your VRChat gallery. Could not verify the uploaded image, so no creation was changed.");
        return $"{BaseUrl}/file/{id}/{number}/file";
    }
    internal async Task<List<(CompanionEntry Person,bool Online)>> CompanionFriendsAsync(Func<bool> valid,bool includeOffline)
    {
        var list=new List<(CompanionEntry,bool)>();
        foreach(bool offline in includeOffline ? new[]{false,true}:new[]{false})
        for(int offset=0;offset<10000;offset+=100)
        {
            var data=await SocialAsync($"auth/user/friends?offline={(offline?"true":"false")}&n=100&offset={offset}",valid);
            if(data is not JArray page) throw new InvalidOperationException("Invalid friend list.");
            foreach(var user in page)
            {
                var id=(string?)user["id"];
                if(id==null || CompanionLibrary.Id(id)!=id || !id.StartsWith("usr_")) continue;
                var location=(string?)user["location"]??"";
                // Never save private join parameters, nonces or access tokens.
                var world=CompanionLibrary.Id(location.Split(':')[0]);
                list.Add((new CompanionEntry{Id=id,Name=(string?)user["displayName"]??id,
                    Status=offline?"offline":(string?)user["status"]??"online",
                    Since=(string?)user["dateAdded"]??"",
                    Location=offline?"":world??(location=="private"?"Private":""),
                    Avatar=offline?"":(string?)user["currentAvatarName"]??(string?)user["currentAvatar"]??
                        System.Text.RegularExpressions.Regex.Match((string?)user["currentAvatarThumbnailImageUrl"]??"", @"file_[a-f0-9-]{36}").Value},!offline));
            }
            if(page.Count<100) break;
            if(offset==9900) throw new InvalidOperationException("Friend list incomplete. Previous data retained.");
        }
        return list;
    }
}

public static class CompanionStatus
{
    private static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(8)};
    public static async Task<string> ReadAsync()
    {
        try
        {
            var status=JObject.Parse(await Client.GetStringAsync("https://status.vrchat.com/api/v2/status.json"))["status"];
            return status?["indicator"]?.ToString()=="none"?"Operational":status?["description"]?.ToString()??"Unknown";
        }
        catch { return "Unknown"; }
    }
}
