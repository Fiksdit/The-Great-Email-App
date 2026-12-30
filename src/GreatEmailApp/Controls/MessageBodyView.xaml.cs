// FILE: src/GreatEmailApp/Controls/MessageBodyView.xaml.cs
// Created: 2026-04-30 | Revised: 2026-12-30 | Rev: 7
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 7: a new email stops the one still loading instead of waiting for it, so a picture
// that never arrives can't leave every later email blank (FIX-2026-12-30-006). BodyNotice.
// Rev 6: email zoom follows AppSettings.Zoom; Ctrl+wheel zoom is saved back to it.
// Rev 5: dark theme rewrites the email's own colours (EmailDarkMode) so inline
// dark text is readable; light theme shows email on white; re-render on theme change.

using System;
using GreatEmailApp.Core.Services;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using GreatEmailApp.Core.Storage;
using GreatEmailApp.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace GreatEmailApp.Controls;

/// <summary>
/// Email body renderer.
///
/// <para><b>Why WebView2 instead of a XAML HTML control:</b> real email HTML is
/// dirty — table layouts, inline styles, MSO comments — and trying to parse it
/// into a XAML tree gives you "your email is broken" complaints forever. Edge's
/// renderer handles all of it correctly, and WebView2 ships on every modern
/// Windows install.</para>
///
/// <para><b>Security stance per rulebook §11:</b>
/// <list type="bullet">
///   <item>JavaScript disabled.</item>
///   <item>External http(s) requests blocked unless the user opts in
///         (per-message via the banner, or globally via Settings → Security).</item>
///   <item>Link clicks open in the system browser, never in-place.</item>
///   <item>Dev tools / context menu / status bar all disabled.</item>
/// </list></para>
/// </summary>
public partial class MessageBodyView : UserControl
{
    public static readonly DependencyProperty MessageProperty =
        DependencyProperty.Register(nameof(Message), typeof(MessageViewModel), typeof(MessageBodyView),
            new PropertyMetadata(null, OnMessageChanged));

    public MessageViewModel? Message
    {
        get => (MessageViewModel?)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    private bool _coreReady;
    private bool _allowImagesForThisMessage;
    private string _pendingHtml = "";
    private bool _initialNavigationConsumed;
    // Tracks the MessageViewModel we're currently subscribed to so we can detach
    // on switch. Required because the body is fetched async AFTER SelectedMessage
    // changes — without subscribing to its PropertyChanged, Render() runs once
    // with an empty body and never sees BodyHtml/BodyPlain populate. See
    // FIX-2026-05-12-001.
    private MessageViewModel? _subscribedMessage;
    // Navigation serialization. FIX-2026-05-12-001 wired the BodyHtml/Plain/Display
    // subscription so a body that arrives 200ms after Message-DP-change still
    // triggers a re-Render. But calling NavigateToString a second time while the
    // first navigation is still in flight is unreliable in WebView2 — the second
    // call sometimes gets dropped, leaving the pane blank until the user picks a
    // different message. Queue any new HTML while a nav is in flight and flush it
    // from NavigationCompleted. See FIX-2026-05-13-003.
    private bool _navigationInFlight;
    private string? _queuedHtml;

    public MessageBodyView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        // Re-render the open message in the new theme's colours. Detached on
        // Unloaded: App.Theme outlives this view.
        Loaded += (_, _) => App.Theme.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => App.Theme.ThemeChanged -= OnThemeChanged;
        Loaded += (_, _) => App.ReadingZoomChanged += OnReadingZoomChanged;
        Unloaded += (_, _) => App.ReadingZoomChanged -= OnReadingZoomChanged;
    }

    // --- Email zoom ------------------------------------------------------- //

    private bool _applyingZoom;

    private void OnReadingZoomChanged(object? sender, EventArgs e) => Dispatcher.Invoke(ApplyZoom);

    private void ApplyZoom()
    {
        if (!_coreReady) return;
        var want = (App.Settings?.Zoom ?? 100) / 100.0;
        if (Math.Abs(Web.ZoomFactor - want) < 0.001) return;
        _applyingZoom = true;
        try { Web.ZoomFactor = want; }
        finally { _applyingZoom = false; }
    }

    // Ctrl+wheel inside the email: keep the saved zoom (and the slider) in step.
    private void OnWebZoomFactorChanged(object? sender, EventArgs e)
    {
        // Ignore anything that happens while an email is loading: only a zoom
        // the user makes (Ctrl+wheel) should be saved.
        if (_applyingZoom || _navigationInFlight) return;
        App.SetReadingZoom((int)Math.Round(Web.ZoomFactor * 100));
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Dispatcher.Invoke(Render);

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_coreReady) return;
        try
        {
            // Per-user data folder — keeps cookies/cache out of Program Files and
            // shared with our other LOCALAPPDATA state.
            var userDataFolder = Path.Combine(AppPaths.Root, "WebView2Data");
            Directory.CreateDirectory(userDataFolder);
            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await Web.EnsureCoreWebView2Async(env);

            var s = Web.CoreWebView2.Settings;
            s.IsScriptEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.AreHostObjectsAllowed = false;
            s.IsZoomControlEnabled = true;

            // Filter EVERY request so we can block external resources before they fly.
            Web.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            Web.CoreWebView2.WebResourceRequested += OnWebResourceRequested;
            Web.CoreWebView2.NavigationStarting += OnNavigationStarting;
            Web.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
            Web.CoreWebView2.NewWindowRequested += OnNewWindowRequested;

            _coreReady = true;
            ApplyZoom();
            Web.ZoomFactorChanged += OnWebZoomFactorChanged;
            if (!string.IsNullOrEmpty(_pendingHtml))
                LoadHtml(_pendingHtml);
        }
        catch (Exception ex)
        {
            // WebView2 runtime missing or corrupt. Show a textual fallback.
            Web.Visibility = Visibility.Collapsed;
            BlockedBanner.Visibility = Visibility.Visible;
            BlockedBanner.Background = System.Windows.Media.Brushes.DarkRed;
            ShowImagesButton.Visibility = Visibility.Collapsed;
            ((TextBlock)((DockPanel)BlockedBanner.Child).Children[1]).Text =
                $"WebView2 runtime unavailable: {ex.Message}. " +
                "Install Microsoft Edge WebView2 Runtime to render email bodies.";
        }
    }

    // --------------------------------------------------------------------- //
    // Body wiring
    // --------------------------------------------------------------------- //

    private static void OnMessageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (MessageBodyView)d;
        view._allowImagesForThisMessage = false;
        view.BlockedBanner.Visibility = Visibility.Collapsed;
        view._initialNavigationConsumed = false;

        // Detach from the previous message and attach to the new one. The body
        // arrives async after MessageBodyView is bound — we need to re-Render
        // when BodyHtml/BodyPlain fires PropertyChanged.
        if (view._subscribedMessage is not null)
            view._subscribedMessage.PropertyChanged -= view.OnMessagePropertyChanged;
        view._subscribedMessage = e.NewValue as MessageViewModel;
        if (view._subscribedMessage is not null)
            view._subscribedMessage.PropertyChanged += view.OnMessagePropertyChanged;

        view.Render();
    }

    private void OnMessagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The body arrives in three notifications (BodyHtml, BodyPlain, BodyDisplay).
        // Render() is idempotent and fast — letting all three trigger keeps the
        // logic obvious; WebView2.NavigateToString coalesces in practice.
        if (e.PropertyName is nameof(MessageViewModel.BodyHtml)
                            or nameof(MessageViewModel.BodyPlain)
                            or nameof(MessageViewModel.BodyDisplay)
                            or nameof(MessageViewModel.BodyNotice))
        {
            Render();
        }
    }

    private void Render()
    {
        var msg = Message;
        if (msg is null)
        {
            LoadHtml(WrapPlainText(""));
            return;
        }

        var preferHtml = App.Settings.ShowHtml && !string.IsNullOrEmpty(msg.BodyHtml);
        var html = preferHtml
            ? WrapHtmlBody(msg.BodyHtml)
            : WrapPlainText(!string.IsNullOrEmpty(msg.BodyPlain) ? msg.BodyPlain
                : !string.IsNullOrEmpty(msg.BodyHtml) ? msg.BodyHtml : msg.BodyNotice);

        LoadHtml(html);
    }

    private void LoadHtml(string html)
    {
        _pendingHtml = html;
        if (!_coreReady) return;

        // If WebView2 is mid-navigate, queue this and let NavigationCompleted flush
        // it. Calling NavigateToString twice in rapid succession races: the second
        // call (the one with the populated body) can be silently dropped, leaving
        // the pane blank. Only the LATEST queued HTML wins — earlier queued values
        // are discarded, which is correct (we only ever want the current body).
        if (_navigationInFlight)
        {
            _queuedHtml = html;
            // A page counts as loading until its last picture arrives, which can be
            // minutes or never. Stopping it raises NavigationCompleted, which loads this one.
            Web.CoreWebView2.Stop();
            return;
        }

        _navigationInFlight = true;
        _initialNavigationConsumed = false;
        Web.NavigateToString(html);
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        _navigationInFlight = false;
        ApplyZoom();
        // Flush any HTML that arrived while we were navigating. Re-entering
        // LoadHtml is safe — the flag is now false so it'll go straight through.
        if (_queuedHtml is not null)
        {
            var html = _queuedHtml;
            _queuedHtml = null;
            LoadHtml(html);
        }
    }

    public void Refresh() => Render();

    // --------------------------------------------------------------------- //
    // Resource and navigation gating
    // --------------------------------------------------------------------- //

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var uri = e.Request.Uri ?? "";

        // The initial NavigateToString turns into "data:text/html,..." or about:blank
        // depending on WebView2 version — always allow those + cid:/data: inline content.
        if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("blob:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // External http(s): block by default. Allow if the user has flipped the
        // global setting OR clicked the per-message Show Images banner.
        var allow = App.Settings.AllowRemoteImages || _allowImagesForThisMessage;
        if (!allow)
        {
            // Surface the banner so the user knows content was withheld. Marshal
            // to UI thread — WebResourceRequested fires off-thread.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (BlockedBanner.Visibility != Visibility.Visible)
                    BlockedBanner.Visibility = Visibility.Visible;
            }));

            // Reply with a 403 stub so the renderer doesn't hang waiting on us.
            e.Response = Web.CoreWebView2.Environment.CreateWebResourceResponse(
                Stream.Null, 403, "Blocked", "");
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // The first navigation per Render() is our own NavigateToString — let it through.
        if (!_initialNavigationConsumed)
        {
            _initialNavigationConsumed = true;
            return;
        }

        // Anything after that is a link click or an in-body meta-refresh / iframe nav.
        // Cancel the WebView2 nav and route through OpenExternal, which whitelists
        // http(s) only. See OpenExternal for why.
        e.Cancel = true;
        OpenExternal(e.Uri);
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        OpenExternal(e.Uri);
    }

    /// <summary>
    /// Forward a URI from the WebView2 to the Windows shell, but ONLY for
    /// http(s) schemes. Email bodies routinely embed mailto:, tel:, webcal:,
    /// outlook:, and assorted tracking schemes. Passing those to
    /// <c>UseShellExecute=true</c> on a machine with no handler surfaces the
    /// Windows "Look for an app in the Microsoft Store to open this link"
    /// popup — and worse, blindly invoking any registered scheme handler from
    /// email-controlled URIs is a security smell. Drop non-http silently;
    /// users can still copy/paste the address. mailto: handled in-app is a
    /// follow-up (open a Compose window).
    /// </summary>
    private static void OpenExternal(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) return;
        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
        }
        catch { /* user can copy it manually */ }
    }

    private void ShowImagesOnce_Click(object sender, RoutedEventArgs e)
    {
        _allowImagesForThisMessage = true;
        BlockedBanner.Visibility = Visibility.Collapsed;
        Render();
    }

    // --------------------------------------------------------------------- //
    // HTML wrapping — give every body the same dark theme + sensible CSS reset.
    // --------------------------------------------------------------------- //

    // Dark theme: our page colours plus EmailDarkMode.Adapt on the email's own
    // colours (an inline color:#111 stayed black on this page before Rev 5).
    // Light theme: the email as its sender designed it, on white.
    private const string DarkThemeCss = @"
        :root { color-scheme: dark; }
        html, body { margin: 0; padding: 16px; }
        body {
            background: #1f1f1f;
            color: #f0f0f0;
            font: 14px/1.55 'Segoe UI Variable', 'Segoe UI', system-ui, sans-serif;
            word-wrap: break-word;
            overflow-wrap: break-word;
        }
        a { color: #5A8BFF; }
        img { max-width: 100%; height: auto; }
        table { max-width: 100%; }
        pre, code { white-space: pre-wrap; word-break: break-word; }
        blockquote {
            margin: 8px 0; padding: 6px 14px;
            border-left: 3px solid #3a3a3a;
            color: #c8c8c8;
        }
    ";

    private const string LightThemeCss = @"
        :root { color-scheme: light; }
        html, body { margin: 0; padding: 16px; }
        body {
            background: #ffffff;
            color: #1a1a1a;
            font: 14px/1.55 'Segoe UI Variable', 'Segoe UI', system-ui, sans-serif;
            word-wrap: break-word;
            overflow-wrap: break-word;
        }
        a { color: #1a56db; }
        img { max-width: 100%; height: auto; }
        table { max-width: 100%; }
        pre, code { white-space: pre-wrap; word-break: break-word; }
        blockquote {
            margin: 8px 0; padding: 6px 14px;
            border-left: 3px solid #d0d0d0;
            color: #555555;
        }
    ";

    private static string WrapHtmlBody(string innerHtml)
    {
        var dark = App.Theme.IsDark;
        var body = dark ? EmailDarkMode.Adapt(innerHtml) : innerHtml;
        return $@"<!doctype html>
<html><head><meta charset=""utf-8"">
<base target=""_blank"">
<style>{(dark ? DarkThemeCss : LightThemeCss)}</style>
</head><body>{body}</body></html>";
    }

    private static string WrapPlainText(string text) =>
        WrapHtmlBody($"<pre style='font-family:inherit;font-size:inherit;'>{WebUtility.HtmlEncode(text ?? "")}</pre>");
}
