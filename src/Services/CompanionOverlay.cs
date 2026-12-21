using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Valve.VR;

namespace VRCGroupTools.Services;

public sealed class CompanionOverlay : IDisposable
{
    const int Width=900,Height=376;
    ulong handle;
    bool initialized;
    public static byte[] Draw(IEnumerable<CompanionEvent> events)
    {
        var visual=new DrawingVisual();
        using(var g=visual.RenderOpen())
        {
            g.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(16,22,36)),null,new Rect(0,0,Width,Height),22,22);
            void Text(string s,int x,int y,int size,int width,Brush color)
            {
                var f=new FormattedText(s.Replace('\r',' ').Replace('\n',' '),CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),size,color,1)
                    {MaxTextWidth=width,MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis};
                g.DrawText(f,new Point(x,y));
            }
            Text("VRCGT   /   LIVE FEED",28,17,24,700,Brushes.LightSkyBlue);
            int y=66;
            foreach(var e in events.Take(6))
            {
                Text(e.At.LocalDateTime.ToString("HH:mm"),28,y,23,92,Brushes.LightGray);
                Text(e.Kind,135,y,23,140,Brushes.Aquamarine);
                Text(e.Name+"   "+e.Detail,282,y,23,590,Brushes.White);y+=50;
            }
            if(y==66)Text("Waiting for matching events…",28,y,24,800,Brushes.White);
        }
        var bitmap=new RenderTargetBitmap(Width,Height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels=new byte[Width*Height*4];
        bitmap.CopyPixels(pixels,Width*4,0);
        for(int i=0;i<pixels.Length;i+=4)(pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);
        return pixels;
    }
    static void Require(EVROverlayError error)
    {
        if((int)error!=0)throw new InvalidOperationException("SteamVR overlay unavailable · "+error);
    }
    public void Start()
    {
        if(!OpenVR.IsHmdPresent())throw new InvalidOperationException("Connect your headset and start SteamVR first.");
        var error=EVRInitError.None;
        if(OpenVR.Init(ref error,EVRApplicationType.VRApplication_Overlay,null)==null || error!=EVRInitError.None)
            throw new InvalidOperationException("SteamVR unavailable · "+error);
        initialized=true;
        Require(OpenVR.Overlay.CreateOverlay("vrcgt.companion.feed","VRCGT live feed",ref handle));
        Require(OpenVR.Overlay.SetOverlayWidthInMeters(handle,0.54f));
        var pose=new HmdMatrix34_t{m0=1,m5=1,m10=1,m3=0.38f,m7=-0.29f,m11=-1.15f};
        Require(OpenVR.Overlay.SetOverlayTransformTrackedDeviceRelative(handle,0,ref pose));
    }
    public void Update(IEnumerable<CompanionEvent> events)
    {
        var frame=GCHandle.Alloc(Draw(events),GCHandleType.Pinned);
        try {Require(OpenVR.Overlay.SetOverlayRaw(handle,frame.AddrOfPinnedObject(),Width,Height,4));}
        finally{frame.Free();}
        Require(OpenVR.Overlay.ShowOverlay(handle));
    }
    public void Dispose()
    {
        if(!initialized)return;
        try{if(handle!=0)OpenVR.Overlay?.DestroyOverlay(handle);}
        finally{OpenVR.Shutdown();initialized=false;handle=0;}
    }
}
