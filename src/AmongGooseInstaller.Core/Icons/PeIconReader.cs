using System.Buffers.Binary;

namespace AmongGooseInstaller.Core.Icons;

/// <summary>
/// Reads the main icon of a program file (PE, e.g. <c>Among Us.exe</c>) as an .ico file, without shell and COM
/// (replaces <c>Interop\ShellIcon.cs</c>). The main icon is the first icon group (RT_GROUP_ICON) in the
/// order of the resource directory, as Windows takes it for index 0: named entries first, then numbered ones.
/// Runs on every system, also on Linux for game files under Proton.
/// </summary>
public static class PeIconReader
{
    private const int RtIcon = 3;
    private const int RtGroupIcon = 14;
    private const long MaxFileSize = 512L * 1024 * 1024;
    private const long MaxIconBytes = 16L * 1024 * 1024;   // total of all images of an icon

    /// <summary>Main icon as the bytes of an .ico file, null if the file is missing, is not a PE or has no icon.</summary>
    public static byte[]? ReadMainIcon(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileSize) return null;
            return ReadMainIcon(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Like <see cref="ReadMainIcon(string)"/>, from the content of the file.</summary>
    public static byte[]? ReadMainIcon(byte[] pe)
    {
        try
        {
            var image = new PeImage(pe);
            if (!image.TryGetResourceRoot(out int root)) return null;

            int? groupDir = image.FindSubdirectory(root, RtGroupIcon);
            if (groupDir == null) return null;
            int? firstGroup = image.FirstEntry(groupDir.Value);
            if (firstGroup == null) return null;
            ReadOnlySpan<byte> group = image.DataOf(firstGroup.Value);

            int? iconDir = image.FindSubdirectory(root, RtIcon);
            if (iconDir == null) return null;

            // GRPICONDIR: reserved, type, count; then 14 bytes per GRPICONDIRENTRY
            if (group.Length < 6) return null;
            int count = BinaryPrimitives.ReadUInt16LittleEndian(group[4..]);
            if (count == 0 || group.Length < 6 + count * 14) return null;

            // Many group entries can point to the same large image: limit the total, otherwise a crafted
            // file would request gigabytes. A real icon is never larger than the file it comes from.
            long limit = Math.Min(pe.Length, MaxIconBytes);
            long sum = 0;
            var images = new List<(byte[] Header, byte[] Data)>();
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> entry = group.Slice(6 + i * 14, 14);
                int id = BinaryPrimitives.ReadUInt16LittleEndian(entry[12..]);
                int? iconEntry = image.FindSubdirectory(iconDir.Value, id);
                int? data = iconEntry == null ? null : image.FirstEntry(iconEntry.Value);
                if (data == null) continue;   // skip a missing single image like the shell does
                ReadOnlySpan<byte> bytes = image.DataOf(data.Value);
                sum += bytes.Length;
                if (sum > limit) return null;
                images.Add((entry[..12].ToArray(), bytes.ToArray()));
            }
            if (images.Count == 0) return null;

            // ICONDIR (6) + ICONDIRENTRY (16 per image, with file offset instead of resource id) + images
            using var ico = new MemoryStream();
            Span<byte> head = stackalloc byte[6];
            BinaryPrimitives.WriteUInt16LittleEndian(head, 0);
            BinaryPrimitives.WriteUInt16LittleEndian(head[2..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(head[4..], (ushort)images.Count);
            ico.Write(head);
            int offset = 6 + images.Count * 16;
            Span<byte> entryBytes = stackalloc byte[16];
            foreach (var (header, bytes) in images)
            {
                header.CopyTo(entryBytes);
                // size from the real data, in case the group miscounted
                BinaryPrimitives.WriteUInt32LittleEndian(entryBytes[8..], (uint)bytes.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(entryBytes[12..], (uint)offset);
                ico.Write(entryBytes);
                offset += bytes.Length;
            }
            foreach (var (_, bytes) in images) ico.Write(bytes);
            return ico.ToArray();
        }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Minimal reader for PE header, sections and resource directory, every position checked.</summary>
    private readonly ref struct PeImage
    {
        private readonly ReadOnlySpan<byte> _pe;
        private readonly int _sections;
        private readonly int _sectionCount;
        private readonly int _resourceRva;

        public PeImage(ReadOnlySpan<byte> pe)
        {
            _pe = pe;
            if (pe.Length < 0x40 || pe[0] != 'M' || pe[1] != 'Z') throw Broken();
            int peHeader = I32(0x3C);
            if (U32(peHeader) != 0x00004550) throw Broken();   // "PE\0\0"
            int coff = peHeader + 4;
            _sectionCount = U16(coff + 2);
            int optionalSize = U16(coff + 16);
            int optional = coff + 20;
            int magic = U16(optional);
            int directories = magic switch
            {
                0x10B => optional + 96,    // PE32
                0x20B => optional + 112,   // PE32+
                _ => throw Broken(),
            };
            int directoryCount = I32(directories - 4);
            _resourceRva = directoryCount > 2 ? I32(directories + 2 * 8) : 0;
            _sections = optional + optionalSize;
            Check(_sections, _sectionCount * 40);
        }

        public bool TryGetResourceRoot(out int offset)
        {
            offset = 0;
            if (_resourceRva == 0) return false;
            offset = ToOffset(_resourceRva);
            return true;
        }

        /// <summary>Entry with this number in a directory, as the file offset of the subdirectory or the data.</summary>
        public int? FindSubdirectory(int directory, int id)
        {
            directory = Unmark(directory);
            int named = U16(directory + 12);
            int ids = U16(directory + 14);
            for (int i = 0; i < named + ids; i++)
            {
                int entry = directory + 16 + i * 8;
                uint name = U32(entry);
                if ((name & 0x80000000) != 0 || name != (uint)id) continue;
                return Target(entry);
            }
            return null;
        }

        /// <summary>First entry of a directory (named ones first, that is how they lie in the file).</summary>
        public int? FirstEntry(int directory)
        {
            directory = Unmark(directory);
            int count = U16(directory + 12) + U16(directory + 14);
            return count == 0 ? null : Target(directory + 16);
        }

        /// <summary>Data of a leaf; a directory is walked down to the first leaf (language).</summary>
        public ReadOnlySpan<byte> DataOf(int node)
        {
            for (int depth = 0; IsDirectory(node); depth++)
            {
                if (depth > 4) throw Broken();
                node = FirstEntry(node) ?? throw Broken();
            }
            int rva = I32(node);
            int size = I32(node + 4);
            int offset = ToOffset(rva);
            Check(offset, size);
            return _pe.Slice(offset, size);
        }

        // subdirectories are returned with bit 30 set so that DataOf recognizes them
        private const int DirectoryMark = 0x40000000;

        private static bool IsDirectory(int node) => (node & DirectoryMark) != 0;
        private static int Unmark(int node) => node & ~DirectoryMark;

        private int Target(int entry)
        {
            uint target = U32(entry + 4);
            int root = ToOffset(_resourceRva);
            int offset = checked(root + (int)(target & 0x7FFFFFFF));
            Check(offset, 16);
            return (target & 0x80000000) != 0 ? offset | DirectoryMark : offset;
        }

        private int ToOffset(int rva)
        {
            for (int i = 0; i < _sectionCount; i++)
            {
                int s = _sections + i * 40;
                int virtualSize = I32(s + 8);
                int virtualAddress = I32(s + 12);
                int rawSize = I32(s + 16);
                int rawPointer = I32(s + 20);
                int span = Math.Max(virtualSize, rawSize);
                if (rva >= virtualAddress && rva < virtualAddress + span)
                {
                    int offset = checked(rawPointer + (rva - virtualAddress));
                    Check(offset, 1);
                    return offset;
                }
            }
            throw Broken();
        }

        private void Check(int offset, int length)
        {
            if (offset < 0 || length < 0 || offset > _pe.Length - length) throw Broken();
        }

        private int U16(int offset) { Check(offset, 2); return BinaryPrimitives.ReadUInt16LittleEndian(_pe[offset..]); }
        private uint U32(int offset) { Check(offset, 4); return BinaryPrimitives.ReadUInt32LittleEndian(_pe[offset..]); }
        private int I32(int offset)
        {
            uint value = U32(offset);
            if (value > int.MaxValue) throw Broken();
            return (int)value;
        }

        private static InvalidDataException Broken() => new("Not a readable program file.");
    }
}
