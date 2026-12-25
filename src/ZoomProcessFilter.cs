using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ZoomHelper
{
    internal sealed class ZoomProcessFilter
    {
        private static readonly HashSet<string> ProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Zoom.exe", "Zoom Workplace.exe", "ZoomWorkplace.exe", "CptHost.exe" };
        private readonly char[] path = new char[1024];

        // Only check background processes if no visible Zoom window was found.
        internal bool IsRunning()
        {
            uint[] ids = new uint[512];
            int bytes;
            while (EnumProcesses(ids, ids.Length * sizeof(uint), out bytes))
            {
                if (bytes < ids.Length * sizeof(uint))
                {
                    for (int i = 0; i < bytes / sizeof(uint); i++)
                        if (Matches(ids[i]))
                            return true;
                    break;
                }
                ids = new uint[ids.Length * 2];
            }
            return false;
        }

        internal bool Matches(uint id)
        {
            const uint queryLimitedInformation = 0x1000;
            using (SafeFileHandle process = OpenProcess(queryLimitedInformation, false, id))
            {
                if (process.IsInvalid)
                    return false;
                int length = GetProcessImageFileName(process, path, path.Length);
                if (length <= 0 || length >= path.Length)
                    return false;
                int start = Array.LastIndexOf(path, '\\', length - 1) + 1;
                return ProcessNames.Contains(new string(path, start, length - start));
            }
        }

        [DllImport("psapi.dll")]
        private static extern bool EnumProcesses([Out] uint[] ids, int size, out int bytes);

        [DllImport("kernel32.dll")]
        private static extern SafeFileHandle OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("psapi.dll", CharSet = CharSet.Unicode)]
        private static extern int GetProcessImageFileName(SafeFileHandle process, [Out] char[] path, int length);
    }
}
