using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

static class EmailTwoFactorTests
{
    const string User = "usr_66666666-6666-6666-6666-666666666666";
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    public static IEnumerable<(string,Func<Task>)> All()
    {
        yield return ("Remembered accounts renew via email or authenticator without a password", async () =>
        {
            foreach (var method in new[] { "emailOtp", "totp" })
            {
                var handler = new AuthHandler(method);
                using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") };
                using var api = new VRChatApiService(http);
                var vm = new BulkAccountLoginViewModel(api);
                var accepted = 0;
                vm.SignedIn += () => accepted++;
                await vm.ResumeAsync(() => api.ResumeForVerificationAsync("fixture-session", "old-factor"));
                Check(vm.NeedsTwoFactor && !api.IsLoggedIn && accepted == 0 && api.GetTwoFactorCookie() == null &&
                    api.GetAuthCookie() == "fixture-session" && handler.Calls == 1, "Pending challenge state invalid");
                await vm.VerifyAsync(handler.ExpectedCode);
                Check(accepted == 1 && api.CurrentUserId == User && handler.Posts == 1 &&
                    handler.LastVerification == "/auth/twofactorauth/" + method.ToLowerInvariant() + "/verify", "Code-only renewal failed");
            }
        });
        yield return ("Cancelled and abandoned verification discard pending state, full expiry falls back to login", async () =>
        {
            foreach (var mode in new[] { "manual", "cancel", "passive", "expired", "valid" })
            {
                var handler = new AuthHandler(mode == "valid" ? null : "totp");
                using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") };
                using var api = new VRChatApiService(http);
                var vm = new BulkAccountLoginViewModel(api);
                if (mode == "passive") await api.RestoreSessionAsync("fixture", null);
                else if (mode == "expired") await vm.ResumeAsync(() => Task.FromResult(new LoginResult { Message = "Session expired" }));
                else await vm.ResumeAsync(() => api.ResumeForVerificationAsync("fixture", null));
                if (mode == "manual") vm.UsePassword();
                if (mode == "cancel") vm.Cancel();
                if (mode == "valid") Check(api.IsLoggedIn && !vm.NeedsTwoFactor, "Valid session not restored");
                else Check(!api.IsLoggedIn && api.GetAuthCookie() == null && handler.Posts == 0 &&
                    (mode == "cancel" || !vm.NeedsTwoFactor), "Unexpected retained sign-in: " + mode);
            }
        });
        yield return ("Email 2FA API casing reaches the email endpoint and completes additional-account authentication", async () =>
        {
            foreach(var type in new[]{"emailOtp","emailotp","EMAILOTP"," emailOtp "})
            {
                var handler=new AuthHandler(type);using var http=new HttpClient(handler){BaseAddress=new("https://offline.invalid/")};
                using var api=new VRChatApiService(http);var vm=new BulkAccountLoginViewModel(api);var accepted=0;vm.SignedIn+=()=>accepted++;
                await vm.LoginAsync("fixture-user","fixture-password");
                Check(vm.NeedsTwoFactor&&vm.AuthTypes.SequenceEqual(new[]{"emailotp"})&&vm.SelectedAuthType=="emailotp"
                    &&vm.Status.Contains("emailed")&&accepted==0,"Email challenge was not recognized");
                await vm.VerifyAsync("123456");
                Check(handler.LastVerification=="/auth/twofactorauth/emailotp/verify"&&handler.Posts==1&&accepted==1&&api.IsLoggedIn&&api.CurrentUserId==User,
                    "Email code was routed incorrectly or session was not authenticated");
            }
        });
        yield return ("Invalid email code keeps the email challenge available for retry", async () =>
        {
            var handler=new AuthHandler("emailOtp"){AcceptCode=false};using var http=new HttpClient(handler){BaseAddress=new("https://offline.invalid/")};
            using var api=new VRChatApiService(http);var vm=new BulkAccountLoginViewModel(api);var accepted=0;vm.SignedIn+=()=>accepted++;
            await vm.LoginAsync("fixture-user","fixture-password");await vm.VerifyAsync("123456");
            Check(!api.IsLoggedIn&&accepted==0&&vm.NeedsTwoFactor&&vm.SelectedAuthType=="emailotp","Rejected code authenticated or lost email challenge");
            handler.AcceptCode=true;await vm.VerifyAsync("123456");Check(accepted==1&&handler.Posts==2,"Retry did not authenticate");
        });
        yield return ("Verification routes normalize method casing and reject unknown methods without a request", async () =>
        {
            foreach(var (type,route) in new[]{("emailOtp","emailotp"),("TOTP","totp"),("OTP","otp")})
            {
                var handler=new AuthHandler(null);using var http=new HttpClient(handler){BaseAddress=new("https://offline.invalid/")};using var api=new VRChatApiService(http);
                Check((await api.Verify2FAAsync("123456",type)).Success&&handler.LastVerification==$"/auth/twofactorauth/{route}/verify","Wrong method endpoint");
                var calls=handler.Calls;Check(!(await api.Verify2FAAsync("123456","unknown-method")).Success&&handler.Calls==calls,"Unknown method fell back to authenticator endpoint");
            }
            Check(TwoFactorMethods.Supported(new[]{"emailOtp","EMAILOTP","totp","unknown"}).SequenceEqual(new[]{"emailotp","totp"}),"Supported methods did not normalize/deduplicate");
        });
        yield return ("Main login also selects the emailOtp challenge correctly", async () =>
        {
            var handler=new AuthHandler("emailOtp");using var http=new HttpClient(handler){BaseAddress=new("https://offline.invalid/")};using var api=new VRChatApiService(http);
            var cache=DispatchProxy.Create<ICacheService,AccountCache>();var vm=new LoginViewModel(api,cache){Username="fixture-user",Password="fixture-password"};
            await vm.LoginCommand.ExecuteAsync(null);Check(vm.ShowTwoFactor&&vm.SelectedAuthType=="emailotp"&&handler.Posts==0&&vm.TwoFactorPrompt.Contains("emailed"),"Main login selected wrong verification method");
        });
        yield return ("Main login accepts a recovery code and retains six-digit email validation", async () =>
        {
            var handler = new AuthHandler("otp") { ExpectedCode = "ABCD-EFGH-1234" };
            using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") };
            using var api = new VRChatApiService(http);
            var vm = new LoginViewModel(api, DispatchProxy.Create<ICacheService,AccountCache>()) { Username = "fixture-user", Password = "fixture-password" };
            await vm.LoginCommand.ExecuteAsync(null);
            Check(vm.TwoFactorPrompt.Contains("recovery"), "Recovery instructions missing");
            vm.SelectedAuthType = "emailotp"; vm.TwoFactorCode = handler.ExpectedCode;
            await vm.Verify2FACommand.ExecuteAsync(null); Check(handler.Posts == 0, "Invalid email code was submitted");
            vm.SelectedAuthType = "otp"; var accepted = 0; vm.LoginSuccessful += () => accepted++;
            await vm.Verify2FACommand.ExecuteAsync(null);
            Check(handler.LastVerification == "/auth/twofactorauth/otp/verify" && accepted == 1, "Recovery code was rejected or misrouted");
        });
    }
    private sealed class AuthHandler(string? challenge) : HttpMessageHandler
    {
        public int Calls,Posts;private int _gets;public string? LastVerification;public bool AcceptCode=true; public string ExpectedCode="123456";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri!.Host!="offline.invalid")throw new Exception("Unexpected live request");Calls++;
            var path=request.RequestUri.AbsolutePath;
            if(request.Method==HttpMethod.Get&&path=="/auth/user")
            {
                var body=++_gets==1&&challenge!=null?JsonSerializer.Serialize(new{requiresTwoFactorAuth=new[]{challenge}})
                    :JsonSerializer.Serialize(new{id=User,displayName="Email fixture"});return Response(HttpStatusCode.OK,body);
            }
            if(request.Method==HttpMethod.Post&&path.StartsWith("/auth/twofactorauth/",StringComparison.Ordinal))
            {
                Posts++;LastVerification=path;var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
                Check(body.RootElement.GetProperty("code").GetString()==ExpectedCode,"Verification code payload changed");
                return Response(AcceptCode?HttpStatusCode.OK:HttpStatusCode.Unauthorized,AcceptCode?"{\"verified\":true}":"{\"error\":{\"message\":\"Invalid code\"}}");
            }
            throw new Exception("Unexpected authentication endpoint");
        }
        private static HttpResponseMessage Response(HttpStatusCode status,string body)=>new(status){Content=new StringContent(body)};
    }
}
