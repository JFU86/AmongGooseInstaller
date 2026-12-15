using System.Collections.Specialized;
using System.ComponentModel;
using AmongGooseInstaller.App.ViewModels;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace AmongGooseInstaller.App.Views;

public partial class StatusBarView : UserControl
{
    // Animation of ProgressBar.Value, 350 ms, QuadraticEase EaseOut; to 0 immediately
    private readonly Transitions _progressTransitions =
    [
        new DoubleTransition { Property = RangeBase.ValueProperty, Duration = TimeSpan.FromMilliseconds(350), Easing = new QuadraticEaseOut() },
    ];

    private StatusViewModel? _vm;

    public StatusBarView()
    {
        InitializeComponent();
        StatusProgress.Transitions = _progressTransitions;
        DataContextChanged += (_, _) => Attach(DataContext as StatusViewModel);
    }

    private void Attach(StatusViewModel? vm)
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnChanged;
            _vm.Lines.CollectionChanged -= OnLines;
        }
        _vm = vm;
        if (vm == null) return;
        vm.PropertyChanged += OnChanged;
        vm.Lines.CollectionChanged += OnLines;
        SetProgress(vm.Percent, animate: false);
        BuildText();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StatusViewModel.Percent) && _vm != null) SetProgress(_vm.Percent, animate: true);
    }

    private void OnLines(object? sender, NotifyCollectionChangedEventArgs e) => BuildText();

    private void SetProgress(int value, bool animate)
    {
        if (!animate || value == 0)
        {
            StatusProgress.Transitions = null;
            StatusProgress.Value = value;
            StatusProgress.Transitions = _progressTransitions;
            return;
        }
        StatusProgress.Value = value;
    }

    /// <summary>Status text line by line: paths in monospace, sub-lines dimmed.</summary>
    private void BuildText()
    {
        var inlines = new InlineCollection();
        if (_vm != null)
        {
            var mono = Conv.FindResource("MonoFont") as FontFamily;
            var muted = Conv.FindResource("MutedBrush") as IBrush;
            bool first = true;
            foreach (var line in _vm.Lines)
            {
                if (!first) inlines.Add(new LineBreak());
                first = false;
                if (line.Muted)
                {
                    inlines.Add(new Run(line.Text) { Foreground = muted, FontSize = 12.5 });
                    continue;
                }
                if (line.Text.Length > 0) inlines.Add(new Run(line.Text));
                if (line.PathPart != null)
                    inlines.Add(new Run(line.PathPart) { FontFamily = mono!, FontSize = 12, Foreground = muted });
            }
        }
        StatusText.Inlines = inlines;
        // For screen readers: the same message as the name of the live region, without control characters
        AutomationProperties.SetName(StatusText, PlainText);
    }

    /// <summary>Displayed message as plain text (one line per line of the status bar).</summary>
    internal string PlainText => _vm == null ? "" :
        string.Join("\n", _vm.Lines.Select(l => l.Text + (l.PathPart ?? "")));
}
