using System.ComponentModel;
using AmongGooseInstaller.App.ViewModels;
using AmongGooseInstaller.Core.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AmongGooseInstaller.App.Views;

/// <summary>
/// Window: frame and corners, height by screen, closing, Esc and focus of the overlays.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>#2E3160 as COLORREF (0x00BBGGRR) for the system-drawn frame.</summary>
    public const int BorderColorRef = 0x0060312E;

    private MainViewModel? _vm;
    private bool _keyboardLast;           // last input came from the keyboard: show the focus ring on opening
    private IInputElement? _focusBeforeDialog;
    private IInputElement? _focusBeforeWelcome;
    private IInputElement? _focusBeforeSettings;
    private bool _dialogOpen, _welcomeOpen, _settingsOpen;
    private bool _prepared;

    /// <summary>Height of the title bar the window can be dragged by.</summary>
    internal const double CaptionHeight = 36;

    public MainWindow()
    {
        MoveDrag = BeginMoveDrag;
        InitializeComponent();
        if (!OperatingSystem.IsWindows())
        {
            // With BorderOnly and an extended client area Avalonia draws its own light frame on X11; the own border is enough
            ExtendClientAreaToDecorationsHint = false;
            WindowDecorations = WindowDecorations.None;
        }
        Header.CloseButton.Click += (_, _) => Close();
        Header.MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        Header.TitleBar.PointerPressed += OnTitleBarPressed;
        // Tunnel: Esc before every control; kind of the last input for the focus ring
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, _) => _keyboardLast = false, RoutingStrategies.Tunnel, handledEventsToo: true);
        DataContextChanged += (_, _) => Attach(DataContext as MainViewModel);
        TabPlay.KeyDown += OnTabKeyDown;
        TabInstall.KeyDown += OnTabKeyDown;
        // The overlays lie above the title bar, but the top 36 px still count as title bar:
        // dragging also works with an open overlay
        foreach (var layer in new[] { WelcomeLayer, SettingsLayer, DialogLayer })
            layer.AddHandler(PointerPressedEvent, OnOverlayCaptionPressed, RoutingStrategies.Tunnel);
    }

    /// <summary>Drag the window; tests replace it because headless knows no dragging.</summary>
    internal Action<PointerPressedEventArgs> MoveDrag { get; set; }

    /// <summary>
    /// Tabs like radio buttons of a group: arrow keys select the other tab and move the focus there
    /// (for RadioButton, Avalonia only moves the focus without selecting).
    /// </summary>
    private void OnTabKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        var other = ReferenceEquals(sender, TabPlay) ? TabInstall : TabPlay;
        other.IsChecked = true;
        other.Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    /// <summary>For the rounded corners (Windows 11); without them the own 1 px border stays.</summary>
    public IWindowEffects? Effects { get; set; }

    /// <summary>true if the system draws corners and border (the own border is then 0).</summary>
    internal bool SystemBorder { get; private set; }

    // ── Setup ────────────────────────────────────────────────────────────────

    private void Attach(MainViewModel? vm)
    {
        if (_vm != null)
        {
            _vm.Dialogs.PropertyChanged -= OnOverlayChanged;
            _vm.Welcome.PropertyChanged -= OnOverlayChanged;
            _vm.Settings.PropertyChanged -= OnOverlayChanged;
        }
        _vm = vm;
        if (vm == null) return;
        vm.Dialogs.PropertyChanged += OnOverlayChanged;
        vm.Welcome.PropertyChanged += OnOverlayChanged;
        vm.Settings.PropertyChanged += OnOverlayChanged;
        _dialogOpen = vm.Dialogs.IsOpen;
        _welcomeOpen = vm.Welcome.IsOpen;
        _settingsOpen = vm.Settings.IsOpen;
    }

    /// <summary>
    /// Before the first display. Window.ShowCore sets IsVisible before the first layout,
    /// before WindowStartupLocation and before the system shows it (Avalonia 12.2.1, order in the IL of
    /// ShowCore); OnOpened would only come after. So the window stands with its maximum height and border from the first frame.
    /// </summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>() && !_prepared)
        {
            _prepared = true;
            PrepareShow();
        }
    }

    private void PrepareShow()
    {
        // Windows 11: rounded corners and border color from the system (DWM); otherwise (Windows 10) the own border stays
        var handle = TryGetPlatformHandle();
        if (Effects != null && handle != null && handle.Handle != 0 && Effects.TryRoundCorners(handle.Handle, BorderColorRef))
        {
            RootBorder.BorderThickness = new Thickness(0);
            SystemBorder = true;
        }
        // Only the maximum height: Bounds and position are only known after the first layout, Avalonia sets the center afterwards
        FitMaxHeight();
        PositionChanged += (_, _) => FitToWorkArea();
        ScalingChanged += (_, _) => FitToWorkArea();
        SizeChanged += (_, a) => { if (a.HeightChanged) KeepOnScreen(); };
    }

    /// <summary>Free area of the screen the window is on, in pixels, and its scaling.</summary>
    private (PixelRect Area, double Scale)? WorkArea()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return null;
        return (screen.WorkingArea, screen.Scaling <= 0 ? 1 : screen.Scaling);
    }

    /// <summary>At most as tall as the screen; if the content does not fit, the area between tabs and status scrolls.</summary>
    internal void FitToWorkArea()
    {
        FitMaxHeight();
        KeepOnScreen();
    }

    private void FitMaxHeight()
    {
        if (WorkArea() is not { } work) return;
        double max = MaxHeightFor(work.Area, work.Scale);
        if (Math.Abs(MaxHeight - max) > 0.5) MaxHeight = max;
    }

    /// <summary>Maximum height in device-independent units: free area in pixels divided by the scaling, rounded down.</summary>
    internal static double MaxHeightFor(PixelRect area, double scale) => Math.Floor(area.Height / (scale <= 0 ? 1 : scale));

    /// <summary>If the window grows (dialog, message), it moves up instead of sticking out at the bottom of the screen.</summary>
    private void KeepOnScreen()
    {
        if (WindowState != WindowState.Normal || !IsVisible || WorkArea() is not { } work) return;
        int height = (int)Math.Ceiling(Bounds.Height * work.Scale);
        if (TopOnScreen(Position.Y, height, work.Area) is { } top)
            Position = new PixelPoint(Position.X, top);
    }

    /// <summary>
    /// New top edge in pixels if the window sticks out at the bottom of the free area (at most up to its
    /// top edge), otherwise null.
    /// </summary>
    internal static int? TopOnScreen(int top, int height, PixelRect area)
    {
        int bottom = area.Y + area.Height;
        return top + height > bottom ? Math.Max(area.Y, bottom - height) : null;
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) != null) return;
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    /// <summary>Pressing in the top 36 px of an open overlay drags the window.</summary>
    private void OnOverlayCaptionPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.GetPosition(this).Y >= CaptionHeight) return;
        e.Handled = true;
        MoveDrag(e);
    }

    // ── Closing ──────────────────────────────────────────────────────────────

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Program exit (update, setup) always closes; the button and Alt+F4 ask the flows
        if (_vm != null && e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
            && !_vm.RequestClose())
            e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm?.OnClosed();
        base.OnClosed(e);
    }

    // ── Keyboard ─────────────────────────────────────────────────────────────

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        _keyboardLast = true;
        // The dialog lies above Welcome and Settings, Esc closes it first (HandleEscape)
        if (e.Key == Key.Escape && _vm != null && _vm.HandleEscape()) e.Handled = true;
    }

    // ── Focus of the overlays ────────────────────────────────────────────────

    private void OnOverlayChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm == null) return;
        bool dialog = _vm.Dialogs.IsOpen, welcome = _vm.Welcome.IsOpen, settings = _vm.Settings.IsOpen;
        bool dialogReplaced = ReferenceEquals(sender, _vm.Dialogs) && e.PropertyName == nameof(_vm.Dialogs.Current);

        if (dialog && (dialogReplaced || !_dialogOpen))
        {
            // Remember focus from outside (not that of a displaced dialog) so that it returns after closing
            var before = FocusManager?.GetFocusedElement();
            if (before != null && !IsInside(before, DialogLayer)) _focusBeforeDialog = before;
            FocusLater(() => DialogOverlay.StartFocus);
        }
        else if (!dialog && _dialogOpen)
        {
            // Decide only when executing: if a new dialog displaces the old one (briefly no dialog), it keeps
            // the remembered focus from outside
            FocusLater(() =>
            {
                if (_vm.Dialogs.IsOpen) return null;
                var target = _focusBeforeDialog;
                _focusBeforeDialog = null;
                return Usable(target) ?? (_vm.Settings.IsOpen ? SettingsOverlay.StartFocus : _vm.Welcome.IsOpen ? WelcomeOverlay.StartFocus : null);
            });
        }

        if (welcome && !_welcomeOpen)
        {
            _focusBeforeWelcome = FocusManager?.GetFocusedElement();
            if (!dialog) FocusLater(() => WelcomeOverlay.StartFocus);
        }
        else if (!welcome && _welcomeOpen)
        {
            var target = _focusBeforeWelcome;
            _focusBeforeWelcome = null;
            // Back to the previous place, otherwise to the gear
            if (!dialog) FocusLater(() => Usable(target) ?? (settings ? SettingsOverlay.StartFocus : Header.SettingsButton));
        }

        if (settings && !_settingsOpen)
        {
            _focusBeforeSettings = FocusManager?.GetFocusedElement();
            if (!dialog && !welcome) FocusLater(() => SettingsOverlay.StartFocus);
        }
        else if (!settings && _settingsOpen)
        {
            var target = _focusBeforeSettings;
            _focusBeforeSettings = null;
            if (!dialog && !welcome) FocusLater(() => Usable(target) ?? Header.SettingsButton);
        }

        _dialogOpen = dialog;
        _welcomeOpen = welcome;
        _settingsOpen = settings;
    }

    private static bool IsInside(IInputElement? element, Visual layer) =>
        element is Visual v && (ReferenceEquals(v, layer) || layer.IsVisualAncestorOf(v));

    private static IInputElement? Usable(IInputElement? element) =>
        element is InputElement { IsEffectivelyVisible: true, IsEffectivelyEnabled: true, Focusable: true } ? element : null;

    /// <summary>
    /// Focus after build. If the last input came from the keyboard, with <see cref="NavigationMethod.Tab"/>,
    /// so that the focus ring is visible (<c>:focus-visible</c>).
    /// </summary>
    private void FocusLater(Func<IInputElement?> target) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (target() is not InputElement element) return;
            // Start button disabled (e.g. the start button with a forbidden location): the first operable element of the overlay
            if (Usable(element) == null && OverlayOf(element) is { } layer && FirstFocusable(layer) is { } first)
                element = first;
            element.Focus(_keyboardLast ? NavigationMethod.Tab : NavigationMethod.Unspecified);
        }, DispatcherPriority.Loaded);

    private AutomationGate? OverlayOf(InputElement element) =>
        new[] { DialogLayer, SettingsLayer, WelcomeLayer }.FirstOrDefault(layer => IsInside(element, layer));

    /// <summary>First visible, enabled element under <paramref name="root"/> reachable by Tab, in tree order.</summary>
    internal static InputElement? FirstFocusable(Visual root) =>
        root.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(e =>
            e.Focusable && KeyboardNavigation.GetIsTabStop(e) && e.IsEffectivelyVisible && e.IsEffectivelyEnabled);
}
