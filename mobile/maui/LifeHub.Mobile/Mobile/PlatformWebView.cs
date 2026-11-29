using Microsoft.AspNetCore.Components.WebView;

namespace LifeHub.Mobile.Mobile;

/// <summary>Web view tweaks: the camera for the barcode scanner, inline video, and no zooming.</summary>
public static partial class PlatformWebView
{
    public static void Initializing(object? sender, BlazorWebViewInitializingEventArgs e)
    {
#if IOS
        e.Configuration.AllowsInlineMediaPlayback = true;
        e.Configuration.MediaTypesRequiringUserActionForPlayback = WebKit.WKAudiovisualMediaTypes.None;
#endif
    }

    /// <summary>
    /// The app went into the background: pause the web view and its scripts, so pages (and, connected to a server, the
    /// live connection's keep-alive messages) stop waking the phone. <see cref="Resume"/> undoes it.
    /// </summary>
    public static void Pause(View? view)
    {
#if ANDROID
        if (view?.Handler?.PlatformView is Android.Webkit.WebView w)
        {
            w.OnPause();
            w.PauseTimers();    // all web views in the app
        }
#endif
    }

    public static void Resume(View? view)
    {
#if ANDROID
        if (view?.Handler?.PlatformView is Android.Webkit.WebView w)
        {
            w.ResumeTimers();
            w.OnResume();
        }
#endif
    }

    public static void Initialized(object? sender, BlazorWebViewInitializedEventArgs e)
    {
#if ANDROID
        CameraChromeClient.Attach(e.WebView);
        e.WebView.Settings.MediaPlaybackRequiresUserGesture = false;
#endif
    }
}
