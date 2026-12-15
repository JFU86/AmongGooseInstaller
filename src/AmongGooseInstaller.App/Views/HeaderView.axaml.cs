using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace AmongGooseInstaller.App.Views;

public partial class HeaderView : UserControl
{
    /// <summary>Number of stars and seed: same layout on every start.</summary>
    public const int StarCount = 55;
    public const int StarSeed = 42;

    public HeaderView()
    {
        InitializeComponent();
        // The stars are drawn once from the measured size of the header, not again on later
        // size changes: the first time the header has a size.
        Hero.SizeChanged += (_, e) =>
        {
            if (StarCanvas.Children.Count == 0 && e.NewSize.Width > 0 && e.NewSize.Height > 0)
                BuildStars(e.NewSize.Width, e.NewSize.Height);
        };
    }

    /// <summary>For tests: the stars are placed.</summary>
    internal Canvas Stars => StarCanvas;

    private void BuildStars(double w, double h)
    {
        StarCanvas.Children.Clear();
        // System.Random with a seed always gives the same sequence (Net5CompatSeedImpl)
        var rng = new Random(StarSeed);
        for (int i = 0; i < StarCount; i++)
        {
            double size = rng.NextDouble() < 0.85 ? 1 : 2;
            var star = new Ellipse
            {
                Width = size, Height = size, Fill = Brushes.White,
                Opacity = 0.25 + rng.NextDouble() * 0.6,
            };
            Canvas.SetLeft(star, rng.NextDouble() * w);
            Canvas.SetTop(star, rng.NextDouble() * h);
            StarCanvas.Children.Add(star);
        }
    }
}
