using System.Buffers.Binary;
using AmongGooseInstaller.Core.Icons;
using AmongGooseInstaller.Core.Launcher;
using AmongGooseInstaller.Core.Platform;
using AmongGooseInstaller.Core.Platform.Windows;

namespace AmongGooseInstaller.Tests.Core;

/// <summary>Single instance (mutex and pipe), test names, shortcuts with environment variables, PE icon limits.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class PlatformFixTests
{
    private static T OnOwnThread<T>(Func<T> work)
    {
        T result = default!;
        var thread = new Thread(() => result = work());
        thread.Start();
        thread.Join();
        return result;
    }

    [Fact]
    public async Task Second_Start_Is_Kept_Out_And_Hands_Its_Command_Over()
    {
        using var core = new TestCore();
        string id = Guid.NewGuid().ToString("N");
        var effects = new FakeEffects();
        var first = new SingleInstance(core.Core.Log, effects, @"Local\AmongUsModLauncher.UnitTest." + id, "AmongUsModLauncher-UnitTest-" + id);
        var second = new SingleInstance(core.Core.Log, effects, first.MutexName, first.PipeName);

        // The first one holds the mutex on its own thread until it "ends"
        using var claimed = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        bool firstGot = false;
        var owner = new Thread(() =>
        {
            using Mutex? mutex = first.Claim(0);
            firstGot = mutex != null;
            claimed.Set();
            end.Wait();
            mutex?.ReleaseMutex();
        });
        owner.Start();
        Assert.True(claimed.Wait(5000, TestContext.Current.CancellationToken));
        Assert.True(firstGot);
        Assert.Null(OnOwnThread(() => second.Claim(0)));   // second start: one is already there

        // Handover via the pipe
        var commands = new List<string?>();
        var received = new SemaphoreSlim(0);
        first.SecondStart += c => { lock (commands) commands.Add(c); received.Release(); };
        first.Listen();
        second.HandOver(SingleInstance.CommandFrom(["--launch", "Mod Ä"]));
        Assert.True(await received.WaitAsync(5000, TestContext.Current.CancellationToken));
        second.HandOver(null);
        Assert.True(await received.WaitAsync(5000, TestContext.Current.CancellationToken));
        Assert.Equal(["launch:Mod Ä", null], commands);
        Assert.Equal(2, effects.Allowed);

        // After the first one ends, a new start gets the role
        end.Set();
        owner.Join();
        Assert.True(OnOwnThread(() =>
        {
            using Mutex? mutex = second.Claim(0);
            mutex?.ReleaseMutex();
            return mutex != null;
        }));
    }

    [Fact]
    public void Abandoned_Mutex_Belongs_To_The_Next_Start()
    {
        using var core = new TestCore();
        string id = Guid.NewGuid().ToString("N");
        var instance = new SingleInstance(core.Core.Log, new FakeEffects(), @"Local\AmongUsModLauncher.UnitTest." + id, "AmongUsModLauncher-UnitTest-" + id);
        Mutex? left = OnOwnThread(() => instance.Claim(0));   // thread ends without release (crash)
        Assert.NotNull(left);
        try
        {
            Assert.True(OnOwnThread(() =>
            {
                using Mutex? mutex = instance.Claim(0);
                mutex?.ReleaseMutex();
                return mutex != null;
            }));
        }
        finally
        {
            left.Dispose();
        }
    }

    [Fact]
    public void Test_Root_Gives_Mutex_And_Pipe_Their_Own_Names()
    {
        using var core = new TestCore();   // TestPaths has a test folder
        var test = new SingleInstance(core.Core.Log, new FakeEffects(), core.Paths);
        Assert.Equal(SingleInstance.DefaultMutexName + ".Test", test.MutexName);
        Assert.Equal(SingleInstance.DefaultPipeName(core.Paths.UserName) + ".Test", test.PipeName);

        using var temp = new TempFolder();
        Assert.EndsWith(".Test", SingleInstance.PipeNameFor(new WindowsPlatformPaths(temp.Path)), StringComparison.Ordinal);
        var real = new WindowsPlatformPaths();
        Assert.Equal(SingleInstance.DefaultMutexName, SingleInstance.MutexNameFor(real));
        Assert.Equal(SingleInstance.DefaultPipeName(Environment.UserName), SingleInstance.PipeNameFor(real));
        Assert.Equal(new SingleInstance(core.Core.Log, new FakeEffects(), Environment.UserName).PipeName, SingleInstance.PipeNameFor(real));
    }

    [Fact]
    public void Shortcut_Target_With_Environment_Variables_Is_Read_Expanded()
    {
        using var temp = new TempFolder();
        var shortcuts = new WindowsShortcuts();
        string link = Path.Combine(temp.Path, "cmd.lnk");
        shortcuts.Create(link, new ShortcutInfo(@"%SystemRoot%\System32\cmd.exe", "", temp.Path, "Eingabe", @"C:\x.ico", 0));

        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "cmd.exe");
        Assert.Equal(expected, shortcuts.Read(link).Target, ignoreCase: true);
    }

    /// <summary>
    /// Smallest PE file with one icon (RT_ICON 1, <paramref name="iconSize"/> bytes) and a group whose
    /// <paramref name="entries"/> entries all point to this one image.
    /// </summary>
    private static byte[] IconPe(int entries, int iconSize)
    {
        const int Raw = 0x200, Va = 0x1000, GroupData = 160;
        int groupLen = 6 + entries * 14;
        int iconData = (GroupData + groupLen + 15) & ~15;
        int sectionLen = iconData + iconSize;
        var pe = new byte[Raw + sectionLen];
        void U16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(at), (ushort)v);
        void U32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(at), v);

        pe[0] = (byte)'M'; pe[1] = (byte)'Z'; U32(0x3C, 0x80);
        U32(0x80, 0x00004550);                    // "PE\0\0"
        U16(0x84, 0x14C); U16(0x86, 1); U16(0x94, 0xE0);
        const int Opt = 0x98;
        U16(Opt, 0x10B); U32(Opt + 92, 16);       // PE32, 16 directories
        U32(Opt + 96 + 16, Va); U32(Opt + 96 + 20, (uint)sectionLen);   // resource directory
        const int Sec = Opt + 0xE0;
        U32(Sec + 8, (uint)sectionLen); U32(Sec + 12, Va); U32(Sec + 16, (uint)sectionLen); U32(Sec + 20, Raw);

        // Resource tree (positions in the section): type → name → language → data pointer
        void Dir(int at, uint id, uint target)
        {
            U16(Raw + at + 14, 1);
            U32(Raw + at + 16, id);
            U32(Raw + at + 20, target);
        }
        U16(Raw + 14, 2);
        U32(Raw + 16, 3); U32(Raw + 20, 0x80000000 | 32);    // RT_ICON
        U32(Raw + 24, 14); U32(Raw + 28, 0x80000000 | 80);   // RT_GROUP_ICON
        Dir(32, 1, 0x80000000 | 56);
        Dir(56, 0x409, 128);
        Dir(80, 1, 0x80000000 | 104);
        Dir(104, 0x409, 144);
        U32(Raw + 128, (uint)(Va + iconData)); U32(Raw + 132, (uint)iconSize);
        U32(Raw + 144, Va + GroupData); U32(Raw + 148, (uint)groupLen);

        U16(Raw + GroupData + 2, 1); U16(Raw + GroupData + 4, entries);
        for (int i = 0; i < entries; i++)
        {
            int e = Raw + GroupData + 6 + i * 14;
            pe[e] = 32; pe[e + 1] = 32;
            U16(e + 4, 1); U16(e + 6, 32); U32(e + 8, (uint)iconSize); U16(e + 12, 1);
        }
        U32(Raw + iconData, 40);                  // BITMAPINFOHEADER
        return pe;
    }

    [Fact]
    public void Icon_Group_Pointing_Many_Times_At_One_Big_Image_Is_Refused()
    {
        // Control: the same construction with two entries is a readable icon
        byte[]? small = PeIconReader.ReadMainIcon(IconPe(2, 100));
        Assert.NotNull(small);
        Assert.Equal(2, BitConverter.ToUInt16(small, 4));
        Assert.Equal(6 + 2 * 16 + 2 * 100, small.Length);

        // 20 entries on 1 MB: 20 MB from a file of a little over 1 MB
        Assert.Null(PeIconReader.ReadMainIcon(IconPe(20, 1024 * 1024)));
        // An image of 6 MB works, one over 16 MB does not (even if the file is that big)
        Assert.NotNull(PeIconReader.ReadMainIcon(IconPe(1, 6 * 1024 * 1024)));
        Assert.Null(PeIconReader.ReadMainIcon(IconPe(1, 17 * 1024 * 1024)));
    }
}
