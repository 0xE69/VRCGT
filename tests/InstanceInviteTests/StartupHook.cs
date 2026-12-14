// Used only by the offline package test. Exit before Main, including on probe failure.
public static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("VRCGT_ARTIFACT_SMOKE") != "1") return;
        var result = 1;
        try
        {
            var thread = new Thread(() =>
            {
                try
                {
                    VerifyTextRendering();
                    Console.WriteLine($"ARTIFACT_SMOKE_PASS WPF=text runtime={Environment.Version} architecture={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
                    result = 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(TimeSpan.FromSeconds(30))) throw new TimeoutException("WPF startup timed out");
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); }
        finally { Environment.Exit(result); }
    }

    private static void VerifyTextRendering()
    {
        // The runtime can load even if the bundled DirectWrite bridge fails at first WPF use.
        var app = new VRCGroupTools.App();
        app.InitializeComponent();
        var label = new System.Windows.Controls.TextBlock
        {
            Text = "VRCGT " + VRCGroupTools.App.Version,
            Foreground = System.Windows.Media.Brushes.White
        };
        label.Measure(new System.Windows.Size(200, 40));
        label.Arrange(new System.Windows.Rect(0, 0, 200, 40));
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(200, 40, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(label);
        var pixels = new int[200 * 40];
        image.CopyPixels(pixels, 200 * 4, 0);
        if (!pixels.Any(pixel => pixel != 0)) throw new InvalidOperationException("Packaged WPF rendered no text");
    }
}
