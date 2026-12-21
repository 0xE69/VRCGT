using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

internal static class ReviewSafetyTests
{
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private sealed class Offline : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Code,string Body)> Responses = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var next = Responses.Dequeue();
            return Task.FromResult(new HttpResponseMessage(next.Code) { Content = new StringContent(next.Body) });
        }
    }

    public static void Run(MainViewModel main, PreviewServices services)
    {
        const string user = "usr_11111111-1111-1111-1111-111111111111";
        var handler = new Offline();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://offline.invalid/") };
        var api = new VRChatApiService(http);
        Task.Run(async () =>
        {
            handler.Responses.Enqueue((HttpStatusCode.OK, "[" + string.Join(",", Enumerable.Repeat("{\"userId\":\""+user+"\"}",100)) + "]"));
            handler.Responses.Enqueue((HttpStatusCode.ServiceUnavailable, ""));
            try { await api.GetGroupBansAsync(main.GroupId); throw new Exception("Partial bans accepted"); }
            catch (HttpRequestException) { }
            handler.Responses.Enqueue((HttpStatusCode.ServiceUnavailable, ""));
            try { await api.GetGroupPostsAsync(main.GroupId); throw new Exception("Post failure accepted"); }
            catch (HttpRequestException) { }
            handler.Responses.Enqueue((HttpStatusCode.OK, "{}"));
            try { await api.GetGroupPostsAsync(main.GroupId); throw new Exception("Missing posts accepted"); }
            catch (Newtonsoft.Json.JsonException) { }
            handler.Responses.Enqueue((HttpStatusCode.OK, "{\"posts\":[]}"));
            handler.Responses.Enqueue((HttpStatusCode.OK, "[]"));
            Check((await api.GetGroupPostsAsync(main.GroupId)).Count == 0 &&
                (await api.GetGroupBansAsync(main.GroupId)).Count == 0, "Valid empty list rejected");
        }).GetAwaiter().GetResult();

        var group = main.GroupId;
        var actorSession = 1L;
        var saves = 0;
        var writes = 0;
        bool fail = false, accept = false;
        TaskCompletionSource<List<GroupPost>>? pending = null;
        services.OverrideCall = (name,args) =>
        {
            switch (name)
            {
                case "get_CurrentGroupId": return group;
                case "get_InvitationSession": return actorSession;
                case "SaveAsync": saves++; return Task.CompletedTask;
                case "GetGroupBansAsync": return fail ? Task.FromException<List<GroupBanEntry>>(new IOException()) :
                    Task.FromResult(new List<GroupBanEntry>{ new() { UserId = user } });
                case "GetGroupPostsAsync": return pending?.Task ?? (fail ? Task.FromException<List<GroupPost>>(new IOException()) :
                    Task.FromResult(new List<GroupPost>{ new() { Id = "abc" } }));
                case "DeleteGroupPostGuardedAsync":
                case "UnbanGroupMemberGuardedAsync":
                    Check((string)args![0]! == group && ((Func<bool>)args[2]!)(), "Stale mutation");
                    writes++;
                    return Task.FromResult(accept);
            }
            return null;
        };
        try
        {
            var bans = new BansListViewModel();
            var posts = new GroupPostsViewModel();
            void Refresh()
            {
                posts.LoadPostsCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                bans.RefreshCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            }
            Refresh();
            var post = posts.Posts.Single();
            var ban = bans.Bans.Single();
            fail = true;
            Refresh();
            Check(saves == 2 && posts.Posts.Single() == post && bans.Bans.Single() == ban,"Refresh overwrote good data");
            posts.Confirm = bans.Confirm = _ => false;
            void Apply()
            {
                posts.DeletePostCommand.ExecuteAsync(post).GetAwaiter().GetResult();
                bans.UnbanCommand.ExecuteAsync(ban).GetAwaiter().GetResult();
            }
            Apply();
            Check(writes == 0, "Declined action submitted");
            posts.Confirm = bans.Confirm = _ => true;
            Apply();
            Check(writes == 2 && posts.Status.Contains("failed") && bans.Status.Contains("failed"),"Rejection reported success");
            group = "grp_22222222-2222-2222-2222-222222222222";
            Apply();
            group = main.GroupId;
            actorSession++;
            Apply();
            Check(writes == 2,"Action survived group or login change");
            fail = false;
            Refresh();
            post = posts.Posts.Single();
            ban = bans.Bans.Single();
            accept = true;
            Apply();
            Check(writes == 4 && posts.Posts.Count == 0 && bans.Bans.Count == 0,"Confirmed action failed");
            pending = new();
            var load = posts.LoadPostsCommand.ExecuteAsync(null);
            posts.ResetGroup();
            pending.SetResult([new GroupPost { Id="late" }]);
            while (!load.IsCompleted) Program.Pump();
            load.GetAwaiter().GetResult();
            Check(posts.Posts.Count == 0, "Late completion repopulated posts");
        }
        finally { services.OverrideCall = null; }

        string[] markers = ["[Behaviour] OnJoinedRoom", "[Behaviour] Successfully joined room"];
        foreach (var first in markers)
        {
            using var log = new MemoryStream();
            log.Write(Encoding.UTF8.GetBytes(first+"\nold\n"+markers.Single(m=>m!=first)+"\nnew\nhttps://exam"));
            var read = CompanionLocal.ReadRoomMedia(log,0,true);
            Check(read.Clear && read.Text.Contains("new") && !read.Text.Contains("old") && !read.Text.Contains("https"),"Room boundary");
            log.Write(Encoding.UTF8.GetBytes("ple.org/\n"));
            var next = CompanionLocal.ReadRoomMedia(log,read.Offset,false);
            Check(next.Text == "https://example.org/\n","Split link");
            log.SetLength(0);
            Check(CompanionLocal.ReadRoomMedia(log,next.Offset,false).Clear,"Truncated log");
        }
        Console.WriteLine("PASS scoped ban and post actions, refresh failures and room boundaries");
    }
}
