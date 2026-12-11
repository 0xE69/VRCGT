using System.IO;
using System.Net;
using System.Net.Http;
using VRCGroupTools.Services;

static class TransferTests
{
    public static IEnumerable<(string, Func<Task>)> All()
    {
        yield return ("Stalled body times out after headers without waiting for HttpClient timeout", async () =>
        {
            using var input = new StalledStream(); using var output = new MemoryStream();
            try { await UpdatePackage.CopyBoundedAsync(input, output, 100, idleTimeout: TimeSpan.FromMilliseconds(100)).WaitAsync(TimeSpan.FromSeconds(5)); throw new Exception("Stall did not stop"); }
            catch (TimeoutException ex) { Check(ex.Message.Contains("stalled"), "Transfer deadline did not trigger"); }
        });
        yield return ("Cancelling a blocked body propagates cancellation, not a timeout", async () =>
        {
            using var input = new StalledStream(); using var output = new MemoryStream(); using var cancellation = new CancellationTokenSource();
            var pending = UpdatePackage.CopyBoundedAsync(input, output, 100, cancellation.Token);
            cancellation.Cancel();
            try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { }
        });
        yield return ("Download reports byte totals then verification and removes cancelled partial ZIP", async () =>
        {
            using var fixture = new UpdateFixture();
            var bytes = File.ReadAllBytes(fixture.Zip(("VRCGroupTools.exe", new byte[] {77,90,1,2,3})));
            using var http = new HttpClient(new DownloadHandler(_ => bytes));
            var service = new UpdateService(() => Task.FromResult<IReadOnlyList<UpdateRelease>>(new[] {PackageTests.FixtureRelease("1.1.21")}), http, "1.1.18");
            Check(await service.CheckForUpdateAsync(), "Candidate missing");
            var values = new List<UpdateProgress>();
            await service.DownloadAndStageAsync(Path.Combine(fixture.Dir,"success"), progress: new InlineProgress(values.Add));
            Check(values.Any(p => p.Bytes == bytes.Length && p.TotalBytes == bytes.Length), "Final byte total missing");
            Check(values[^1].Stage == "Update verified" && values.Any(p => p.Stage == "Verifying and extracting update"), "Verification feedback missing");
            using var cancellation = new CancellationTokenSource();
            var cancelled = Path.Combine(fixture.Dir,"cancelled");
            try
            {
                await service.DownloadAndStageAsync(cancelled, cancellation.Token, new InlineProgress(p => { if(p.Bytes > 0) cancellation.Cancel(); }));
                throw new Exception("Cancelled download staged");
            }
            catch(OperationCanceledException) { }
            Check(!File.Exists(Path.Combine(cancelled,"update.zip")) && !Directory.Exists(Path.Combine(cancelled,"staged")), "Cancelled package retained or staged");
        });
        yield return ("Truncated body is rejected and partial ZIP removed", async () =>
        {
            using var fixture = new UpdateFixture();
            using var http = new HttpClient(new TruncatedHandler());
            var service = new UpdateService(() => Task.FromResult<IReadOnlyList<UpdateRelease>>(new[] {PackageTests.FixtureRelease("1.1.21")}), http, "1.1.18");
            Check(await service.CheckForUpdateAsync(), "Candidate missing");
            var path = Path.Combine(fixture.Dir,"partial");
            try { await service.DownloadAndStageAsync(path); throw new Exception("Truncated body accepted"); }
            catch(InvalidDataException ex) { Check(ex.Message.Contains("incomplete"), "Wrong truncation error"); }
            Check(!File.Exists(Path.Combine(path,"update.zip")), "Partial ZIP retained");
        });
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private sealed class InlineProgress(Action<UpdateProgress> report) : IProgress<UpdateProgress>
    { public void Report(UpdateProgress value) => report(value); }
    private sealed class StalledStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); return 0; }
    }
    private sealed class TruncatedHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var content = new ByteArrayContent(new byte[]{77,90,1}); content.Headers.ContentLength = 100;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
