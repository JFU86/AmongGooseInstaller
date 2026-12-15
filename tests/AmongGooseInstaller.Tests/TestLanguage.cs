using System.Runtime.CompilerServices;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Tests;

/// <summary>
/// The existing tests expect the German texts word for word, so the whole test run starts in German. A test that
/// needs English reads the table directly (<see cref="Strings.ResourceManager"/>).
/// </summary>
internal static class TestLanguage
{
    [ModuleInitializer]
    internal static void UseGerman() => UiLanguage.Apply(UiLanguage.German);
}
