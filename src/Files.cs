using System;
using System.Text;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CClear
{
    sealed class Snapshot
    {
        public string Path;
        public long Size, Written, Created;
        public ulong Id;
        public uint Volume;
        public Rule Rule;
    }

    // Open a single file, compare it with the scan and mark that same handle for
    // deletion. Never recurse during cleanup or hand an entire directory to a shell.
    static class CheckedFile
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Info
        {
            public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh,
                WriteLow, WriteHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        const uint ReadAttributes = 0x80, Delete = 0x10000, OpenExisting = 3, NoFollow = 0x00200000;
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr sa,
            uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle handle, out Info result);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint length, uint flags);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref int deleteFile, uint size);

        static long Combine(uint high, uint low) { return ((long)high << 32) | low; }
        static bool Same(SafeFileHandle handle, Snapshot file, out Info info)
        {
            if (!GetFileInformationByHandle(handle, out info) || info.Links != 1 ||
                ((FileAttributes)info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory |
                FileAttributes.Offline | FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.Encrypted)) != 0 ||
                file.Size != Combine(info.SizeHigh, info.SizeLow) ||
                file.Written != Combine(info.WriteHigh, info.WriteLow) ||
                file.Created != Combine(info.CreatedHigh, info.CreatedLow)) return false;
            var final = new StringBuilder(512);
            uint count = GetFinalPathNameByHandle(handle, final, (uint)final.Capacity, 0);
            return count > 0 && count < final.Capacity &&
                final.ToString().Equals(@"\\?\" + file.Path, StringComparison.OrdinalIgnoreCase);
        }

        public static Snapshot Capture(FileInfo file, Rule rule)
        {
            var snapshot = new Snapshot { Rule=rule, Path=file.FullName, Size=file.Length,
                Written=file.LastWriteTimeUtc.ToFileTimeUtc(), Created=file.CreationTimeUtc.ToFileTimeUtc() };
            using (var h = CreateFile(snapshot.Path, ReadAttributes, FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero, OpenExisting, NoFollow, IntPtr.Zero))
            {
                Info data;
                if (h.IsInvalid || !Same(h, snapshot, out data)) return null;
                snapshot.Volume = data.Volume;
                snapshot.Id = (ulong)Combine(data.IndexHigh, data.IndexLow);
                return snapshot;
            }
        }

        public static string Remove(Snapshot file)
        {
            if (file.Rule.Risk == Risk.View ||
#if TESTS
                !file.Path.StartsWith(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sample-"), StringComparison.OrdinalIgnoreCase) ||
#else
                !file.Path.StartsWith(@"C:\", StringComparison.OrdinalIgnoreCase) ||
#endif
                !file.Path.StartsWith(file.Rule.Root + "\\", StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Path.GetFullPath(file.Path), file.Path, StringComparison.OrdinalIgnoreCase)) return "路径不符";
            var current = new FileInfo(file.Path);
            for (DirectoryInfo dir = current.Directory; dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) return "目录链接";
            if (!current.Exists || !file.Rule.Accepts(current, DateTime.UtcNow)) return "已变更或不存在";
            using (var h = CreateFile(file.Path, ReadAttributes | Delete, FileShare.None,
                IntPtr.Zero, OpenExisting, NoFollow, IntPtr.Zero))
            {
                if (h.IsInvalid) return "占用或无权限";
                Info data;
                if (!Same(h, file, out data) || data.Volume != file.Volume ||
                    (ulong)Combine(data.IndexHigh, data.IndexLow) != file.Id) return "文件已变更";
                int deleteFile = 1;
                if (!SetFileInformationByHandle(h, 4, ref deleteFile, 4)) return "删除失败";
            }
            return null;
        }
    }
}
