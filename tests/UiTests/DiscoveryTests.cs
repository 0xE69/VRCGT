using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VRCGroupTools.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

internal static class DiscoveryTests
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    public static WorldSuggestion Example(int index)
    {
        string[] names = ["Neon Heights", "The Sky Club", "Afterglow", "Seaside Terrace", "Starfall Lodge", "Cloud Nine"];
        string[] authors = ["Nova", "SkyRiver", "Orion", "Alex", "Raine", "Northlight"];
        string[] tags = ["cyberpunk", "club", "retro", "beach", "space", "dream"];
        return new($"wrld_00000000-0000-0000-0000-{index:000000000000}",
            names[index % 6] + (index >= 6 ? " II" : ""), authors[index % 6], (index % 5 + 1) * 10,
            null, index % 3 != 0, index == 0 ? ["cyberpunk", "chill"] : [tags[index % 6], "chill"]);
    }

    private sealed class Listings : HttpMessageHandler
    {
        public bool Tagged;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var query = Uri.UnescapeDataString(request.RequestUri!.Query);
            Tagged = request.Method == HttpMethod.Get && query.Contains("tag=author_tag_game,author_tag_games,author_tag_minigames")
                && !query.Contains("system_approved") && query.Contains("releaseStatus=public");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                [
                  {"id":"wrld_33333333-1111-1111-1111-111111111111","releaseStatus":"public","name":"Neon","authorName":"Alex","capacity":24,
                   "tags":["system_approved","author_tag_game"],"unityPackages":[{"platform":"android"}],"thumbnailImageUrl":"file:///untrusted"},
                  {"id":"wrld_33333333-1111-1111-1111-111111111111","releaseStatus":"public","name":"Duplicate"},
                  {"id":"wrld_33333333-1111-1111-1111-111111111112","releaseStatus":"private","name":"Private"},
                  {"id":"wrld_33333333-1111-1111-1111-111111111113","releaseStatus":"public","name":"Lounge",
                   "supportedPlatforms":["android"],"thumbnailImageUrl":"https://api.vrchat.cloud/api/1/file/example"},
                  {"id":"bad","releaseStatus":"public","name":"Bad"}
                ]
                """) });
        }
    }

    public static void Run(InstanceCreatorViewModel creator, PreviewServices services, string output)
    {
        var handler = new Listings();
        using var api = new VRChatApiService(new HttpClient(handler) { BaseAddress = new Uri("https://offline.invalid/") });
        var games = WorldCategory.Browse.Single(c => c.Name == "Games");
        var listed = Task.Run(() => api.DiscoverWorldsAsync(games, default)).GetAwaiter().GetResult();
        Check(handler.Tagged && listed.Count == 2 && listed.All(w => w.Quest) && listed[0].Tags.SequenceEqual(["game"])
            && listed[0].Thumbnail == null && listed[1].Thumbnail != null, "Theme query, filtering, Quest or thumbnail checks failed");

        var group = services.Groups[0];
        var prior = group.SavedWorlds;
        group.SavedWorlds = [];
        var calls = 0;
        var data = Enumerable.Range(0, 13).Select(Example).ToArray();
        var model = creator.Discovery;
        services.Discover = (_, _) => { calls++; return Task.FromResult<IReadOnlyList<WorldSuggestion>>(data); };
        var view = new InstanceCreatorView { DataContext = creator };
        var frame = new Border { Padding = new Thickness(20), Child = view };
        void Render(string label, int width = 1160, int height = 810)
        {
            // Reattach the offscreen tree so dynamic resources resolve against the current app palette.
            frame.Child = null;
            frame.Child = view;
            frame.Background = (Brush)Application.Current.FindResource("VrcCanvas");
            Program.Render(frame, width, height, Path.Combine(output, label + ".png"));
        }
        void Browse(WorldCategory category) => model.BrowseCommand.ExecuteAsync(category).GetAwaiter().GetResult();
        try
        {
            creator.ResetGroup();
            creator.Region = "Japan";
            creator.DisplayName = "Friday meetup";
            creator.GroupAccess = "Plus";
            creator.QueueEnabled = true;
            creator.AgeGateEnabled = true;
            Render("WorldExplorer-entry", 850, 660);
            creator.DiscoverWorldsCommand.Execute(null);
            Check(model.IsOpen && model.Gallery && calls == 0 && model.Categories.Length == 24, "Gallery should open offline");
            Render("WorldExplorer-themes");
            Render("WorldExplorer-compact", 850, 660);
            Render("WorldExplorer-zoom", 685, 525);
            Browse(WorldCategory.ForYou);
            Check(calls == 0 && model.Cards.Count == 0, "Empty profile made a request");
            Browse(WorldCategory.Popular);
            Check(model.Cards.Count == 6 && model.HasNext && !model.HasPrevious, model.Message);
            model.ToggleSavedCommand.Execute(model.Cards[1]);
            Check(group.SavedWorlds.Single().Id == data[1].Id, "Bookmark did not save");
            Check(model.Cards.Select(c => c.Art).Distinct().Count() == 6, "Theme artwork ignored the leading creator tag");
            Render("WorldExplorer-results");
            model.NextPageCommand.Execute(null);
            Check(model.Cards[0].World.Id == data[6].Id, "Next six repeated the first page");
            model.NextPageCommand.Execute(null);
            Check(!model.HasNext && model.Cards.Count == 1, "Last page failed");
            model.PreviousPageCommand.Execute(null);
            model.QuestOnly = true;
            model.CapacityIndex = 4;
            Check(model.Cards.Count > 0 && model.Cards.All(c => c.World.Quest && c.World.Capacity >= 40) && !model.HasPrevious, "Wrong filters");
            model.CapacityIndex = 8;
            Check(model.Cards.Count == 0 && model.Message.Length > 0, "No empty state");
            model.ClearFiltersCommand.Execute(null);
            Browse(WorldCategory.Popular);
            Check(calls == 1, "Local filters, paging or cache fetched again");
            Browse(WorldCategory.ForYou);
            Check(model.Cards[0].World.Id == data[7].Id && model.Cards[0].Match != null && !model.Cards.Any(c => c.IsSaved), "Personal ranking failed");
            Render("WorldExplorer-for-you", 850, 660);
            Browse(games);
            Render("WorldExplorer-theme-results", 850, 660);
            WorkspaceTheme.Apply("Light");
            Render("WorldExplorer-light", 850, 660);
            Render("WorldExplorer-light-zoom", 685, 525);
            WorkspaceTheme.Apply("Dark");
            Browse(WorldCategory.Saved);
            services.FailSettingsSave = true;
            model.ToggleSavedCommand.Execute(model.Cards.Single());
            Check(model.SavedCount == 1 && model.Notice.Contains("unchanged"), "Failed save lost bookmark");
            services.FailSettingsSave = false;
            model.UseSuggestionCommand.Execute(model.Cards.Single());
            Check(!model.IsOpen && creator.WorldId == data[1].Id && creator.WorldName == data[1].Name && creator.DisplayName == "Friday meetup"
                && creator.GroupAccess == "Plus" && creator.Region == "Japan" && creator.AgeGateEnabled && creator.QueueEnabled
                && creator.Plans.Count == 0, "Selection replaced draft options or created a link");
            creator.DiscoverWorldsCommand.Execute(null);
            Browse(WorldCategory.Saved);
            model.ToggleSavedCommand.Execute(model.Cards.Single());
            Check(model.SavedCount == 0 && !model.Cards.Any(), "Unsave did not remove card");
            var pending = new TaskCompletionSource<IReadOnlyList<WorldSuggestion>>();
            CancellationToken signal = default;
            services.Discover = (_, token) => { signal = token; return pending.Task; };
            var late = model.BrowseCommand.ExecuteAsync(model.Categories.Last());
            Check(model.Loading, "No loading state");
            Browse(WorldCategory.Saved);
            Check(signal.IsCancellationRequested && !model.Loading, "Theme change did not cancel");
            pending.SetResult(data);
            late.GetAwaiter().GetResult();
            Check(!model.Cards.Any(), "Late response replaced Saved");
            services.Discover = (_, _) => throw new HttpRequestException("Busy", null, HttpStatusCode.TooManyRequests);
            Browse(model.Categories.Last());
            Check(model.Message.Contains("busy") && !model.Loading, "Missing error recovery");
            pending = new();
            services.Discover = (_, _) => pending.Task;
            late = model.BrowseCommand.ExecuteAsync(model.Categories.Last());
            creator.ResetGroup();
            pending.SetResult(data);
            late.GetAwaiter().GetResult();
            Check(!model.IsOpen && !model.Cards.Any() && creator.WorldId == "", "Stale discovery crossed a group change");
            Console.WriteLine("PASS world discovery, public tags, paging, filters, local ranking, bookmarks, draft safety and cancellation");
        }
        finally
        {
            WorkspaceTheme.Apply("Dark");
            group.SavedWorlds = prior;
            services.FailSettingsSave = false;
            services.Discover = null;
            creator.ResetGroup();
            view.DataContext = null;
        }
    }
}
