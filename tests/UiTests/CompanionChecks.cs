using System.Net;
using System.Net.Http;
using System.Text.Json;
using VRCGroupTools.Services;

internal static class CompanionChecks
{
    const string Me="usr_11111111-1111-1111-1111-111111111111";
    const string Other="usr_22222222-2222-2222-2222-222222222222";
    const string FileId="file_77777777-7777-7777-7777-777777777777";
    sealed class Fixture : HttpMessageHandler
    {
        public int Calls;
        public string Owner=Me;
        public bool Limited;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            if(req.RequestUri?.Host!="offline.invalid")throw new Exception("Live transport forbidden");
            Calls++;
            if(Limited)return new(HttpStatusCode.TooManyRequests);
            object reply;
            switch(req.RequestUri.AbsolutePath)
            {
                case "/auth/user":reply=new{id=Me,displayName="Test"};break;
                case "/auth/user/friends":
                    reply=req.RequestUri.Query.Contains("offline=true")?Array.Empty<object>():
                        new object[]{new{id=Other,displayName="Alex",status="active",location="wrld_12345678-1234-1234-1234-123456789abc:123~private(private-data)",currentAvatar="Demo"}};
                    break;
                case "/file/image":
                    var bytes=await req.Content!.ReadAsStringAsync(ct);
                    if(req.Method!=HttpMethod.Post || !bytes.Contains("gallery") || !bytes.Contains("image/png"))throw new Exception("Upload shape");
                    reply=new{id=FileId,ownerId=Owner,versions=new[]{new{version=2}}};break;
                default:throw new Exception("Unexpected request");
            }
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(reply))};
        }
    }
    public static async Task Run()
    {
        var h=new Fixture();
        using var client=new HttpClient(h){BaseAddress=new("https://offline.invalid/")};
        using var api=new VRChatApiService(client);
        if(!(await api.RestoreSessionAsync("fixture",null)).Success)throw new Exception("Fixture login");
        var list=await api.CompanionFriendsAsync(()=>true,true);
        if(list.Count!=1 || list[0].Person.Location.Contains("private-data") || list[0].Person.Avatar!="Demo")throw new Exception("Presence redaction");
        byte[] png=[137,80,78,71,13,10,26,10];
        var link=await api.UploadCompanionImageAsync(png,()=>true);
        if(!link.EndsWith("/"+FileId+"/2/file"))throw new Exception("Unexpected cover");
        h.Owner=Other;
        try{await api.UploadCompanionImageAsync(png,()=>true);throw new Exception("Incorrect owner");}catch(InvalidOperationException){}
        var calls=h.Calls;
        try{await api.SocialAsync("auth/user",()=>false);throw new Exception("Session guard");}catch(OperationCanceledException){}
        if(h.Calls!=calls)throw new Exception("Invalid session requested network");
        h.Limited=true;
        for(int i=0;i<2;i++)
            try{await api.SocialAsync("auth/user",()=>true);throw new Exception("Limit ignored");}catch(InvalidOperationException){}
        if(h.Calls!=calls+1)throw new Exception("Cooldown retry");
        var proof=CompanionLocal.Approval(["example.exe"],Me);
        if(!CompanionLocal.Approved(["example.exe"],Me,proof)||CompanionLocal.Approved(["other.exe"],Me,proof)||
            CompanionLocal.Approved(["example.exe"],Other,proof))throw new Exception("Desktop approval scope");
        Console.WriteLine("PASS Companion mock transport, upload ownership, redaction, rate limit and desktop app approval");
    }
}
