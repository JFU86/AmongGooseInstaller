using AmongGooseInstaller.App.Design;
using AmongGooseInstaller.App.Views;
using AmongGooseInstaller.App.Views.Overlays;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace AmongGooseInstaller.Tests.Views;

/// <summary>
/// Sample data of the preview (Design\DesignData.cs): in the real program it never arises, in the preview it yields
/// views without binding errors.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class DesignDataTests
{
    private static readonly string DesignRoot = Path.Combine(Path.GetTempPath(), "AmongUsModLauncher.Design");

    [AvaloniaFact]
    public void Views_Outside_Design_Mode_Create_No_Sample_Data()
    {
        Assert.False(Design.IsDesignMode);
        int before = DesignData.Created;

        // Every view without DataContext and the window with real ViewModels: d:DataContext must trigger nothing
        Control[] views =
        [
            new HeaderView(), new PlayView(), new InstallView(), new StatusBarView(), new UpdateBannerView(), new ModRowView(),
            new DialogOverlay(), new WelcomeOverlay(), new SettingsOverlay(), new LocationRow(),
        ];
        foreach (var view in views)
        {
            var window = new Window { Content = view, Width = 680, Height = 400 };
            window.Show();
            ViewScene.Pump();
            Assert.Null(view.DataContext);
            window.Close();
        }
        using (var s = new ViewScene().WithRows().Show())
            Assert.NotNull(s.Window.DataContext);

        Assert.Equal(before, DesignData.Created);
    }

    [AvaloniaFact]
    public void App_Assembly_Calls_Design_Data_Only_From_Itself()
    {
        // The XAML compiler removes d: properties in the build: no type outside Design refers to DesignData
        var asm = typeof(DesignData).Assembly;
        string file = asm.Location;
        using var stream = File.OpenRead(file);
        using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
        var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        int designType = System.Reflection.Metadata.Ecma335.MetadataTokens.GetToken(
            md.TypeDefinitions.Single(h => md.GetString(md.GetTypeDefinition(h).Name) == nameof(DesignData)
                                           && md.GetString(md.GetTypeDefinition(h).Namespace) == typeof(DesignData).Namespace));
        var designMethods = new HashSet<int>(md.GetTypeDefinition((System.Reflection.Metadata.TypeDefinitionHandle)
            System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(designType)).GetMethods()
            .Select(h => System.Reflection.Metadata.Ecma335.MetadataTokens.GetToken(h)));

        var callers = new List<string>();
        foreach (var typeHandle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(typeHandle);
            var outer = type;
            while (outer.GetDeclaringType() is { IsNil: false } parent) outer = md.GetTypeDefinition(parent);
            string ns = md.GetString(outer.Namespace);
            if (ns.StartsWith(typeof(DesignData).Namespace!, StringComparison.Ordinal)) continue;
            foreach (var mh in type.GetMethods())
            {
                var method = md.GetMethodDefinition(mh);
                if (method.RelativeVirtualAddress == 0) continue;
                var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!;
                // call (0x28), callvirt (0x6F), ldftn (0xFE 0x06) and ldvirtftn (0xFE 0x07) with a 4-byte token, so that also
                // a method pointer (delegate to DesignData) counts: roughly via the bytes, but without false alarms, because
                // only method tokens of DesignData count
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    bool call = il[i] is 0x28 or 0x6F && designMethods.Contains(BitConverter.ToInt32(il, i + 1));
                    bool pointer = i + 5 < il.Length && il[i] == 0xFE && il[i + 1] is 0x06 or 0x07
                                   && designMethods.Contains(BitConverter.ToInt32(il, i + 2));
                    if (call || pointer) callers.Add($"{ns}.{md.GetString(type.Name)}.{md.GetString(method.Name)}");
                }
            }
        }
        Assert.Empty(callers);
    }

    [AvaloniaFact]
    public void Preview_Data_Binds_Without_Errors()
    {
        // Re-created preview: the same objects that d:DataContext delivers in design mode. Design.IsDesignMode
        // cannot be set from outside (only the preview host); the sample scene lies under %TEMP%.
        BindingErrors.Start();
        try
        {
            (Control View, object? Data)[] previews =
            [
                (new MainWindowContent(), DesignData.Main),
                (new InstallView(), DesignData.Install),
                (new StatusBarView(), DesignData.Status),
                (new DialogOverlay(), DesignData.Dialog),
                (new WelcomeOverlay(), DesignData.Welcome),
                (new SettingsOverlay(), DesignData.Settings),
            ];
            Assert.NotNull(DesignData.Dialog);
            foreach (var (view, data) in previews)
            {
                if (view is MainWindowContent) continue;
                var window = new Window { Content = view, DataContext = data, Width = 680, SizeToContent = SizeToContent.Height };
                window.Show();
                ViewScene.Pump(5);
                window.Close();
            }
            var main = new MainWindow { DataContext = DesignData.Main };
            main.Show();
            ViewScene.Pump(5);
            Assert.True(DesignData.Main.Play.Rows.Count >= 4);
            ViewShots.Save(main, "90-design-main", "Preview sample data: main window");
            main.Close();
            BindingErrors.AssertNone();
            Assert.True(DesignData.Created >= 1);
        }
        finally
        {
            try { Directory.Delete(DesignRoot, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class MainWindowContent : Control;
}
