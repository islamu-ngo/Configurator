namespace Configurator.Desktop.NativeHost;

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Styling;
using Configurator.Desktop.Composition;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;
using SukiUI.Controls;

internal static partial class Program
{
    private static async Task FrameAsync(MainWindow window)
    {
        window.UpdateLayout();
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.RequestAnimationFrame(_ => rendered.TrySetResult());
        await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
    }

    private static PixelRect FramebufferBounds(MainWindow window, Control control)
    {
        PixelPoint windowOrigin = window.PointToScreen(default);
        PixelPoint first = control.PointToScreen(default);
        PixelPoint last = control.PointToScreen(new Point(x: control.Bounds.Width, y: control.Bounds.Height));
        return new PixelRect(x: Math.Min(val1: first.X, val2: last.X) - windowOrigin.X, y: Math.Min(val1: first.Y, val2: last.Y) - windowOrigin.Y,
            width: Math.Abs(last.X - first.X), height: Math.Abs(last.Y - first.Y));
    }

    private static async Task CaptureX11WindowAsync(MainWindow window, string path)
    {
        // A UI animation callback can run before the compositor paints the new tab.
        window.UpdateLayout();
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var compositor = ElementComposition.GetElementVisual(window)?.Compositor
            ?? throw new QualificationException("framebuffer-compositor-unavailable");
        var batch = compositor.RequestCompositionBatchCommitAsync();
        await batch.Rendered.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        if (window.TryGetPlatformHandle() is not { Handle: not 0, HandleDescriptor: "XID" } platform)
            throw new QualificationException("framebuffer-window-missing");
        var import = new ProcessStartInfo("magick") { UseShellExecute = false };
        import.ArgumentList.Add("import");
        import.ArgumentList.Add("-screen");
        import.ArgumentList.Add("-window");
        import.ArgumentList.Add(platform.Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
        import.ArgumentList.Add(path);
        using var process = Process.Start(import) ?? throw new QualificationException("framebuffer-capture-unavailable");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            throw new QualificationException("framebuffer-capture-timeout");
        }
        Require(process.ExitCode == 0, "framebuffer-capture-failed");
    }

    private static async Task WaitForCompactStageRailAsync(MainWindow window)
    {
        var rail = window.GetNamedControl<SukiSideMenu>("StageRail");
        bool Collapsed() => !rail.IsMenuExpanded && rail.Bounds.Width is > 0 and <= 64;
        long start = Stopwatch.GetTimestamp();
        // Client resize precedes the stage menu's width transition.
        while (!Collapsed() && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(2))
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        Require(Collapsed(), "responsive-stage-rail-did-not-collapse");
        await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
    }

    private static async Task WaitForInlineSectionRailAsync(MainWindow window)
    {
        var rail = window.GetNamedControl<ListBox>("SectionRail");
        var editor = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
        var split = window.GetNamedControl<SplitView>("WorkspaceSplitView");
        long start = Stopwatch.GetTimestamp();
        // Resized reports the client size before the pane finishes its transition.
        // Wait for the measured predicate on a frame, rather than delaying by a guessed duration.
        while (!InlineSectionRailFits(rail: rail, editor: editor, split) && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(2))
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        Require(InlineSectionRailFits(rail: rail, editor: editor, split), "framebuffer-inline-rail-did-not-settle");
    }

    private static bool InlineSectionRailFits(Control rail, Control editor, SplitView split)
    {
        static (int Left, int Right) HorizontalPixels(Control control)
        {
            int start = control.PointToScreen(default).X;
            int end = control.PointToScreen(new Point(x: control.Bounds.Width, y: 0)).X;
            return (Math.Min(val1: start, val2: end), Math.Max(val1: start, val2: end));
        }

        if (!split.IsPaneOpen || split.DisplayMode != SplitViewDisplayMode.Inline || !rail.IsEffectivelyVisible)
            return false;

        var (railLeft, railRight) = HorizontalPixels(rail);
        var (editorLeft, editorRight) = HorizontalPixels(editor);
        var (splitLeft, splitRight) = HorizontalPixels(split);
        return rail.Bounds.Width >= DesktopWorkspaceLayout.StartDockMinWidth - 1 &&
            railLeft >= splitLeft - 1 && railRight <= splitRight + 1 &&
            (railRight <= editorLeft + 1 || editorRight <= railLeft + 1);
    }

    private static async Task ResizeAsync(MainWindow window, Size size)
    {
        var resized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, WindowResizedEventArgs args)
        {
            if (args.ClientSize == size) resized.TrySetResult();
        }
        window.Resized += Changed;
        try
        {
            window.Width = size.Width;
            window.Height = size.Height;
            if (window.ClientSize == size) resized.TrySetResult();
            await resized.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            await FrameAsync(window).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { window.Resized -= Changed; }
    }

    /// <summary>Captures only synthetic fixture workspaces, never operator inputs or picker contents.</summary>
    private static async Task CaptureAsync(MainWindow window, string state, Popup? activePopup = null)
    {
        if (_captureDirectory is null) return;
        double originalWidth = window.Width;
        double originalHeight = window.Height;
        var appearance = ((App)Application.Current!).Appearance;
        int originalAppearance = appearance.AppearanceIndex;
        var scroll = window.GetNamedControl<ScrollViewer>("WorkspaceScroll");
        Vector originalOffset = scroll.Offset;
        foreach (var (index, theme) in new[] { (1, ThemeVariant.Light), (2, ThemeVariant.Dark) })
        {
            appearance.AppearanceIndex = index;
            foreach (var (width, height, name) in new[] { (960, 800, "desktop"), (600, 540, "minimum"), (1440, 1000, "wide") })
            {
                var resized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void SizeChanged(object? sender, WindowResizedEventArgs args)
                {
                    if (args.ClientSize.Width == width && args.ClientSize.Height == height)
                        resized.TrySetResult();
                }
                window.Resized += SizeChanged;
                try
                {
                    window.Width = width;
                    window.Height = height;
                    if (window.ClientSize.Width == width && window.ClientSize.Height == height)
                        resized.TrySetResult();
                    try { await resized.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true); }
                    catch (TimeoutException) { throw new QualificationException("capture-resize-timeout"); }
                    window.UpdateLayout();
                    await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                    foreach (string position in state.StartsWith("typed-editing-", StringComparison.Ordinal) ||
                        state is "selected-output-review" or "selected-output-save-result"
                        ? new[] { "", "middle", "end" } : new[] { "", "end" })
                    {
                        double distance = Math.Max(val1: 0, val2: scroll.Extent.Height - scroll.Viewport.Height);
                        scroll.Offset = new Vector(x: 0, y: position == "end" ? distance : 0);
                        if (position == "middle")
                        {
                            Control anchorControl = state.StartsWith("typed-editing-", StringComparison.Ordinal)
                                ? Input<TextBox>(window, "Fixed caption")
                                : window.GetNamedControl<ComboBox>("ImportPurpose");
                            Require(anchorControl.IsEffectivelyVisible, "capture-middle-control-hidden");
                            Point anchor = anchorControl.TranslatePoint(default, scroll)
                                ?? throw new QualificationException("capture-map-anchor");
                            scroll.Offset = new Vector(x: 0, y: Math.Max(val1: 0, val2: scroll.Offset.Y + anchor.Y - 60));
                        }
                        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        window.RequestAnimationFrame(_ => rendered.TrySetResult());
                        await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                        double scale = window.RenderScaling;
                        var pixels = new PixelSize(width: (int)Math.Ceiling(window.ClientSize.Width * scale),
                            height: (int)Math.Ceiling(window.ClientSize.Height * scale));
                        string captureName = $"{state}-{name}-{theme.Key}{(position.Length == 0 ? "" : "-" + position)}";
                        double rasterDpi;
                        using (var bitmap = new RenderTargetBitmap(pixels, new Vector(x: 96 * scale, y: 96 * scale)))
                        {
                            bitmap.Render(window);
                            rasterDpi = bitmap.Dpi.X;
                            bitmap.Save(Path.Combine(path1: _captureDirectory, path2: captureName + ".png"), PngBitmapEncoderOptions.Default);
                        }
                        if (activePopup is { Child: Control popupChild })
                        {
                            Require(activePopup.IsOpen && popupChild.Bounds.Width > 0 && popupChild.Bounds.Height > 0,
                                "capture-popup-not-rendered");
                            TopLevel popupRoot = TopLevel.GetTopLevel(popupChild) ??
                                throw new QualificationException("capture-popup-root-missing");
                            var popupRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            popupRoot.RequestAnimationFrame(_ => popupRendered.TrySetResult());
                            await popupRendered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                            double popupScale = popupRoot.RenderScaling;
                            using var popupBitmap = new RenderTargetBitmap(
                                new PixelSize(width: (int)Math.Ceiling(popupRoot.ClientSize.Width * popupScale),
                                    height: (int)Math.Ceiling(popupRoot.ClientSize.Height * popupScale)),
                                new Vector(x: 96 * popupScale, y: 96 * popupScale));
                            popupBitmap.Render(popupRoot);
                            popupBitmap.Save(Path.Combine(path1: _captureDirectory, path2: captureName + "-popup.png"),
                                PngBitmapEncoderOptions.Default);
                        }
                        double FontRole(string role)
                        {
                            Require(window.TryFindResource(role, window.ActualThemeVariant, out object? value) &&
                                value is double, "capture-font-role-missing");
                            return (double)value!;
                        }
                        await File.WriteAllTextAsync(path: Path.Combine(path1: _captureDirectory, path2: captureName + ".json"),
                            contents: JsonSerializer.Serialize(new
                            {
                                schemaVersion = 2,
                                check = _currentCheck,
                                state,
                                viewport = new { width = window.ClientSize.Width, height = window.ClientSize.Height },
                                pixels = new { width = pixels.Width, height = pixels.Height },
                                renderScale = scale,
                                rasterDpi,
                                uiCulture = CultureInfo.CurrentUICulture.Name,
                                definitionLocale = (window.DataContext as DesktopShellViewModel)?.Workspace.SelectedLocale,
                                appearance = window.ActualThemeVariant.Key.ToString(),
                                appearancePreference = (window.DataContext as DesktopShellViewModel)?.AppearanceIndex,
                                bodyFontSize = FontRole("WorkspaceTextSize"),
                                headingFontSize = FontRole("WorkspaceHeadingSize"),
                                titleFontSize = FontRole("WorkspaceTitleSize"),
                                textScale = FontRole("WorkspaceTextSize") / 14d,
                                scrollOffset = new { x = scroll.Offset.X, y = scroll.Offset.Y },
                                renderedTextFontSizes = window.GetLogicalDescendants().OfType<TextBlock>()
                                    .Where(control => control.IsEffectivelyVisible).Select(control => control.FontSize)
                                    .Distinct().Order().ToArray(),
                                popupCaptured = activePopup?.IsOpen == true,
                                payloadAssemblies = PayloadIdentities()
                            })).ConfigureAwait(continueOnCapturedContext: true);
                    }
                }
                finally { window.Resized -= SizeChanged; }
            }
        }
        appearance.AppearanceIndex = originalAppearance;
        await ResizeAsync(window, new Size(width: originalWidth, height: originalHeight)).ConfigureAwait(continueOnCapturedContext: true);
        scroll.Offset = originalOffset;
        window.UpdateLayout();
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    private static object[] PayloadIdentities() => AppDomain.CurrentDomain.GetAssemblies()
        .Where(assembly => !assembly.IsDynamic &&
            assembly.GetName().Name?.StartsWith("Configurator.", StringComparison.Ordinal) == true)
        .OrderBy(assembly => assembly.GetName().Name, StringComparer.Ordinal)
        .Select(assembly =>
        {
            Require(!string.IsNullOrEmpty(assembly.Location), "payload-assembly-location-unavailable");
            using Stream payload = File.OpenRead(assembly.Location);
            return (object)new
            {
                name = assembly.GetName().Name,
                moduleVersionId = assembly.ManifestModule.ModuleVersionId,
                sha256 = Convert.ToHexStringLower(SHA256.HashData(payload))
            };
        }).ToArray();
}
