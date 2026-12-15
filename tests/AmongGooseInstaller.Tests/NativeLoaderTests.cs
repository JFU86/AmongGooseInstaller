using System.Collections.Concurrent;
using System.Security.Cryptography;
using AmongGooseInstaller.Core.Startup;

namespace AmongGooseInstaller.Tests;

public class NativeLoaderTests
{
    private static readonly byte[] SkiaBytes = [1, 2, 3, 4, 5];
    private static readonly byte[] HarfBytes = [9, 8, 7];

    private static NativeBundle Bundle(string folder = "0123456789ABCDEF", byte[]? skiaContent = null) => new(
        folder,
        [
            new NativeFile("libSkiaSharp.dll", SkiaBytes.Length, Convert.ToHexString(SHA256.HashData(SkiaBytes))),
            new NativeFile("libHarfBuzzSharp.dll", HarfBytes.Length, Convert.ToHexString(SHA256.HashData(HarfBytes))),
        ],
        name => new MemoryStream(name == "libSkiaSharp.dll" ? skiaContent ?? SkiaBytes : HarfBytes));

    [Fact]
    public void Extracts_Into_Hash_Folder_And_Loads_Every_File_By_Full_Path()
    {
        using var temp = new TempFolder();
        var loaded = new List<string>();
        var dir = new NativeLoader(Bundle(), loaded.Add).Prepare(temp.Path);

        Assert.Equal(Path.Combine(temp.Path, "native", "0123456789ABCDEF"), dir);
        Assert.Equal(SkiaBytes, File.ReadAllBytes(Path.Combine(dir, "libSkiaSharp.dll")));
        Assert.Equal([Path.Combine(dir, "libSkiaSharp.dll"), Path.Combine(dir, "libHarfBuzzSharp.dll")], loaded);
    }

    [Fact]
    public void Second_Start_Uses_Existing_Folder_Without_Writing()
    {
        using var temp = new TempFolder();
        var dir = new NativeLoader(Bundle(), _ => { }).Prepare(temp.Path);
        var written = File.GetLastWriteTimeUtc(Path.Combine(dir, "libSkiaSharp.dll"));
        var opened = 0;
        var bundle = new NativeBundle(Bundle().FolderName, Bundle().Files, _ => { opened++; return new MemoryStream(); });

        Assert.Equal(dir, new NativeLoader(bundle, _ => { }).Prepare(temp.Path));
        Assert.Equal(0, opened);
        Assert.Equal(written, File.GetLastWriteTimeUtc(Path.Combine(dir, "libSkiaSharp.dll")));
    }

    [Fact]
    public void Corrupt_Embedded_File_Is_Rejected_And_Leaves_No_Folder()
    {
        using var temp = new TempFolder();
        var loader = new NativeLoader(Bundle(skiaContent: [1, 2, 3, 4, 6]), _ => { });

        Assert.Throws<InvalidDataException>(() => loader.Prepare(temp.Path));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "native", "0123456789ABCDEF")));
    }

    [Fact]
    public void Incomplete_Folder_Is_Replaced()
    {
        using var temp = new TempFolder();
        var dir = Path.Combine(temp.Path, "native", "0123456789ABCDEF");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "libSkiaSharp.dll"), [1]);

        Assert.Equal(dir, new NativeLoader(Bundle(), _ => { }).Prepare(temp.Path));
        Assert.Equal(SkiaBytes, File.ReadAllBytes(Path.Combine(dir, "libSkiaSharp.dll")));
    }

    [Fact]
    public void Incomplete_Folder_In_Use_Falls_Back_To_Next_Name()
    {
        using var temp = new TempFolder();
        var dir = Path.Combine(temp.Path, "native", "0123456789ABCDEF");
        Directory.CreateDirectory(dir);
        var held = Path.Combine(dir, "libSkiaSharp.dll");
        File.WriteAllBytes(held, [1]);
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(dir + "-1", new NativeLoader(Bundle(), _ => { }).Prepare(temp.Path));
        }
    }

    [Fact]
    public void Cleans_Old_Versions_And_Dead_Temp_Folders_But_Nothing_Else()
    {
        using var temp = new TempFolder();
        var native = Path.Combine(temp.Path, "native");
        var oldVersion = Directory.CreateDirectory(Path.Combine(native, "FFFFFFFFFFFFFFFF")).FullName;
        var deadTemp = Directory.CreateDirectory(Path.Combine(native, "FFFFFFFFFFFFFFFF.tmp-999999999")).FullName;
        var liveTemp = Directory.CreateDirectory(Path.Combine(native, $"EEEEEEEEEEEEEEEE.tmp-{Environment.ProcessId}")).FullName;
        var foreign = Directory.CreateDirectory(Path.Combine(native, "eigener Ordner")).FullName;

        new NativeLoader(Bundle(), _ => { }).Prepare(temp.Path);

        Assert.False(Directory.Exists(oldVersion));
        Assert.False(Directory.Exists(deadTemp));
        Assert.True(Directory.Exists(liveTemp));
        Assert.True(Directory.Exists(foreign));
    }

    [Fact]
    public void Concurrent_Starts_Extract_Once_And_All_Load_The_Same_Folder()
    {
        using var temp = new TempFolder();
        var extractions = 0;
        var results = new ConcurrentBag<string>();
        var waits = new ConcurrentBag<TimeSpan>();
        var errors = new ConcurrentBag<Exception>();
        using var start = new Barrier(4);

        var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
        {
            var loader = new NativeLoader(Bundle(), _ => { }, afterWriteForTests: () =>
            {
                Interlocked.Increment(ref extractions);
                Thread.Sleep(1000); // holds the lock so that the other starts surely have to wait
            });
            try
            {
                start.SignalAndWait();
                results.Add(loader.Prepare(temp.Path));
                waits.Add(loader.LastLockWait);
            }
            catch (Exception ex)
            {
                errors.Add(ex); // an exception in the raw thread would otherwise end the test host
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());

        Assert.Empty(errors);
        Assert.Equal(1, extractions);
        Assert.Single(results.Distinct());
        // Whoever did not extract had to wait for the lock (the extractor holds it for 1 s)
        Assert.Contains(waits, w => w >= TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public void Damaged_Folder_With_Right_Size_Is_Extracted_Again_When_Loading_Fails()
    {
        using var temp = new TempFolder();
        var dir = Path.Combine(temp.Path, "native", "0123456789ABCDEF");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "libSkiaSharp.dll"), [0, 0, 0, 0, 0]); // right size, wrong content
        File.WriteAllBytes(Path.Combine(dir, "libHarfBuzzSharp.dll"), HarfBytes);
        var loader = new NativeLoader(Bundle(), path =>
        {
            if (File.ReadAllBytes(path).SequenceEqual(new byte[5])) throw new BadImageFormatException("kaputt");
        });

        var used = loader.Prepare(temp.Path);

        Assert.Equal(SkiaBytes, File.ReadAllBytes(Path.Combine(used, "libSkiaSharp.dll")));
        Assert.True(loader.LastExtracted);
    }

    [Fact]
    public void After_Load_Error_A_Damaged_Alternative_Folder_Is_Skipped_Too()
    {
        using var temp = new TempFolder();
        foreach (var name in new[] { "0123456789ABCDEF", "0123456789ABCDEF-1" })
        {
            var dir = Directory.CreateDirectory(Path.Combine(temp.Path, "native", name)).FullName;
            File.WriteAllBytes(Path.Combine(dir, "libSkiaSharp.dll"), new byte[5]); // right size, wrong content
            File.WriteAllBytes(Path.Combine(dir, "libHarfBuzzSharp.dll"), HarfBytes);
        }
        var loader = new NativeLoader(Bundle(), path =>
        {
            if (File.ReadAllBytes(path).SequenceEqual(new byte[5])) throw new BadImageFormatException("kaputt");
        });

        var used = loader.Prepare(temp.Path);

        Assert.Equal(SkiaBytes, File.ReadAllBytes(Path.Combine(used, "libSkiaSharp.dll")));
    }

    [Fact]
    public void Intact_Folder_That_Does_Not_Load_Reports_Load_Error()
    {
        using var temp = new TempFolder();
        var loader = new NativeLoader(Bundle(), _ => throw new DllNotFoundException("missing"));

        Assert.Throws<NativeLoadException>(() => loader.Prepare(temp.Path));
    }

    [Fact]
    public void Cleanup_Keeps_Temp_Folder_Of_A_Process_It_May_Not_Inspect_And_Does_Not_Throw()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var temp = new TempFolder();
        // PID 4 is the System process on Windows: GetProcessById works, HasExited is denied
        var systemTemp = Directory.CreateDirectory(Path.Combine(temp.Path, "native", "FFFFFFFFFFFFFFFF.tmp-4")).FullName;

        new NativeLoader(Bundle(), _ => { }).Prepare(temp.Path);

        Assert.True(Directory.Exists(systemTemp));
    }

    [Fact]
    public void Old_Version_Folder_In_Use_Stays_Without_Error()
    {
        using var temp = new TempFolder();
        var old = Directory.CreateDirectory(Path.Combine(temp.Path, "native", "FFFFFFFFFFFFFFFF")).FullName;
        var held = Path.Combine(old, "libSkiaSharp.dll");
        File.WriteAllBytes(held, [1]);

        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            new NativeLoader(Bundle(), _ => { }).Prepare(temp.Path);
        }

        Assert.True(File.Exists(held));
    }

    [Fact]
    public void All_Folder_Names_Blocked_Gives_IOException()
    {
        using var temp = new TempFolder();
        var holds = new List<FileStream>();
        try
        {
            foreach (var name in new[] { "", "-1", "-2", "-3", "-4", "-5" })
            {
                var dir = Directory.CreateDirectory(Path.Combine(temp.Path, "native", "0123456789ABCDEF" + name)).FullName;
                var file = Path.Combine(dir, "libSkiaSharp.dll");
                File.WriteAllBytes(file, [1]);
                holds.Add(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None));
            }

            Assert.Throws<IOException>(() => new NativeLoader(Bundle(), _ => { }).Prepare(temp.Path));
        }
        finally
        {
            holds.ForEach(h => h.Dispose());
        }
    }

    [Fact]
    public void Unusable_First_Root_Falls_Back_To_Second()
    {
        using var temp = new TempFolder();
        var blocked = Path.Combine(temp.Path, "is-a-file");
        File.WriteAllText(blocked, "");
        var second = Path.Combine(temp.Path, "temp");

        var dir = new NativeLoader(Bundle(), _ => { }).Prepare([blocked, second]);

        Assert.StartsWith(second, dir);
    }

    [Fact]
    public void Move_Is_Retried_And_Gives_Up_After_The_Last_Attempt()
    {
        var calls = 0;
        NativeLoader.MoveWithRetry("a", "b", (_, _) => { if (++calls < 3) throw new IOException("locked"); }, 5, TimeSpan.Zero);
        Assert.Equal(3, calls);

        calls = 0;
        Assert.Throws<UnauthorizedAccessException>(() =>
            NativeLoader.MoveWithRetry("a", "b", (_, _) => { calls++; throw new UnauthorizedAccessException(); }, 4, TimeSpan.Zero));
        Assert.Equal(4, calls);
    }

    [Fact]
    public void Lock_Timeout_Falls_Back_To_Next_Root()
    {
        using var temp = new TempFolder();
        var first = Path.Combine(temp.Path, "data");
        var second = Path.Combine(temp.Path, "temp");
        Directory.CreateDirectory(Path.Combine(first, "native"));
        using var held = new FileStream(Path.Combine(first, "native", ".lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        var dir = new NativeLoader(Bundle(), _ => { }, TimeSpan.FromMilliseconds(200)).Prepare([first, second]);

        Assert.StartsWith(second, dir);
    }

    [Fact]
    public void Empty_Bundle_Does_Nothing()
    {
        using var temp = new TempFolder();
        var bundle = new NativeBundle("", [], _ => throw new InvalidOperationException());

        Assert.Equal("", new NativeLoader(bundle, _ => throw new InvalidOperationException()).Prepare(temp.Path));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "native")));
    }
}
