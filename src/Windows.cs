using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace DriverFit
{
    /// <summary>
    /// Every call into Windows lives here. All of them only read.
    /// cfgmgr32 answers questions about the devices, setupapi reads driver files
    /// with the same code Windows uses when it installs one.
    /// </summary>
    internal static class Win
    {
        internal static readonly IntPtr InvalidHandle = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        internal struct PropertyKey
        {
            public Guid Group;
            public uint Id;

            public PropertyKey(string group, uint id)
            {
                Group = new Guid(group);
                Id = id;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct InfLine
        {
            public IntPtr Inf;
            public IntPtr CurrentInf;
            public uint Section;
            public uint Line;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DeviceData
        {
            public int Size;
            public Guid ClassGuid;
            public uint Instance;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct InstallParams
        {
            public int Size;
            public uint Flags;
            public uint FlagsEx;
            public IntPtr Parent;
            public IntPtr Handler;
            public IntPtr HandlerContext;
            public IntPtr FileQueue;
            public IntPtr ClassReserved;
            public uint Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DriverPath;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DriverData
        {
            public int Size;
            public uint DriverType;
            public IntPtr Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string Description;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string Manufacturer;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string Provider;
            public uint DateLow;
            public uint DateHigh;
            public ulong Version;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DriverParams
        {
            public int Size;
            public uint Rank;
            public uint Flags;
            public IntPtr PrivateData;
            public uint Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        private struct FoundFile
        {
            public uint Attributes;
            public long Created, Accessed, Written;
            public uint SizeHigh, SizeLow;
            public uint LinkKind;
            public uint Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string ShortName;
        }

        // ---- cfgmgr32: the devices ------------------------------------------------

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, byte[] buffer, ref uint size, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Class_PropertyW(ref Guid id, ref PropertyKey key, out uint type, byte[] buffer, ref uint size, uint flags);

        // ---- icons and files --------------------------------------------------------

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHDefExtractIconW(string file, int index, uint flags, out IntPtr large, IntPtr small, uint size);

        [DllImport("user32.dll")]
        internal static extern bool DestroyIcon(IntPtr icon);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileW(string path, out FoundFile found);

        [DllImport("kernel32.dll")]
        private static extern bool FindClose(IntPtr search);

        // ---- setupapi: the driver files --------------------------------------------

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr SetupOpenInfFileW(string path, string infClass, uint style, out uint errorLine);

        [DllImport("setupapi.dll")]
        internal static extern void SetupCloseInfFile(IntPtr inf);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupFindFirstLineW(IntPtr inf, string section, string key, out InfLine line);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupFindNextLine(ref InfLine current, out InfLine next);

        [DllImport("setupapi.dll")]
        internal static extern uint SetupGetFieldCount(ref InfLine line);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupGetStringFieldW(ref InfLine line, uint index, StringBuilder buffer, uint size, out uint needed);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetActualModelsSectionW(ref InfLine line, IntPtr platform, StringBuilder section, uint size, out uint needed, IntPtr reserved);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupGetInfDriverStoreLocationW(string name, IntPtr platform, string locale, StringBuilder path, uint size, out uint needed);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr parent);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string id, IntPtr parent, uint flags, ref DeviceData device);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiGetDeviceInstallParamsW(IntPtr set, ref DeviceData device, ref InstallParams parameters);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiSetDeviceInstallParamsW(IntPtr set, ref DeviceData device, ref InstallParams parameters);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref DeviceData device, uint type);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupDiDestroyDriverInfoList(IntPtr set, ref DeviceData device, uint type);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiEnumDriverInfoW(IntPtr set, ref DeviceData device, uint type, uint index, ref DriverData driver);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiGetDriverInstallParamsW(IntPtr set, ref DeviceData device, ref DriverData driver, ref DriverParams parameters);

        // ---- small helpers -----------------------------------------------------------

        private const uint PresentOnly = 0x100;
        private const uint BufferSmall = 26;

        internal static List<string> PresentDeviceIds()
        {
            return DeviceIds(PresentOnly);
        }

        /// <summary>Also devices that were connected once and are not now.</summary>
        internal static List<string> AllDeviceIds()
        {
            return DeviceIds(0);
        }

        private static List<string> DeviceIds(uint filter)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                uint length;
                uint result = CM_Get_Device_ID_List_SizeW(out length, null, filter);
                if (result != 0)
                    throw new InvalidOperationException("Windows did not return the device list (code " + result + ").");

                char[] buffer = new char[length + 1024];
                result = CM_Get_Device_ID_ListW(null, buffer, (uint)buffer.Length, filter);
                if (result == BufferSmall)
                    continue; // something was plugged in between the two calls
                if (result != 0)
                    throw new InvalidOperationException("Windows did not return the device list (code " + result + ").");
                return SplitList(new string(buffer));
            }
            throw new InvalidOperationException("The devices kept changing while Windows was listing them.");
        }

        internal static bool FindDevice(string id, out uint node)
        {
            const uint AlsoDisconnected = 1;
            return CM_Locate_DevNodeW(out node, id, AlsoDisconnected) == 0;
        }

        internal static byte[] Property(uint node, PropertyKey key)
        {
            uint type;
            uint size = 0;
            uint result = CM_Get_DevNode_PropertyW(node, ref key, out type, null, ref size, 0);
            if (result != BufferSmall || size == 0)
                return null;
            byte[] data = new byte[size];
            result = CM_Get_DevNode_PropertyW(node, ref key, out type, data, ref size, 0);
            return result == 0 ? data : null;
        }

        internal static string TextProperty(uint node, PropertyKey key)
        {
            byte[] data = Property(node, key);
            return data == null ? "" : Encoding.Unicode.GetString(data).TrimEnd('\0').Trim();
        }

        internal static List<string> ListProperty(uint node, PropertyKey key)
        {
            byte[] data = Property(node, key);
            return data == null ? new List<string>() : SplitList(Encoding.Unicode.GetString(data));
        }

        internal static uint NumberProperty(uint node, PropertyKey key)
        {
            byte[] data = Property(node, key);
            return data == null || data.Length < 4 ? 0 : BitConverter.ToUInt32(data, 0);
        }

        internal static DateTime? DateProperty(uint node, PropertyKey key)
        {
            byte[] data = Property(node, key);
            return data == null || data.Length < 8 ? null : Date(BitConverter.ToUInt32(data, 0), BitConverter.ToUInt32(data, 4));
        }

        internal static Guid GuidProperty(uint node, PropertyKey key)
        {
            byte[] data = Property(node, key);
            return data == null || data.Length != 16 ? Guid.Empty : new Guid(data);
        }

        internal static DateTime? Date(uint low, uint high)
        {
            long ticks = ((long)high << 32) | low;
            return ticks <= 0 ? (DateTime?)null : DateTime.FromFileTimeUtc(ticks).Date;
        }

        internal static string VersionText(ulong version)
        {
            return string.Join(".", version >> 48, (version >> 32) & 0xFFFF, (version >> 16) & 0xFFFF, version & 0xFFFF);
        }

        /// <summary>
        /// The icon Windows shows for a kind of device, or zero. The caller has to destroy it.
        /// </summary>
        internal static IntPtr ClassIcon(Guid deviceClass, int size)
        {
            PropertyKey iconPath = new PropertyKey("259abffc-50a7-47ce-af08-68c9a7d73366", 12);
            uint type, length = 0;
            if (CM_Get_Class_PropertyW(ref deviceClass, ref iconPath, out type, null, ref length, 0) != BufferSmall)
                return IntPtr.Zero;
            byte[] data = new byte[length];
            if (CM_Get_Class_PropertyW(ref deviceClass, ref iconPath, out type, data, ref length, 0) != 0)
                return IntPtr.Zero;

            foreach (string place in SplitList(Encoding.Unicode.GetString(data)))
            {
                // like %SystemRoot%\System32\setupapi.dll,-5
                int comma = place.LastIndexOf(',');
                int index = 0;
                if (comma > 0 && !int.TryParse(place.Substring(comma + 1), out index))
                    continue;
                string file = Environment.ExpandEnvironmentVariables(comma > 0 ? place.Substring(0, comma) : place);
                IntPtr icon;
                if (SHDefExtractIconW(file, index, 0, out icon, IntPtr.Zero, (uint)size) == 0 && icon != IntPtr.Zero)
                    return icon;
            }
            return IntPtr.Zero;
        }

        /// <summary>
        /// True for a folder that only points to another one. OneDrive marks its folders in the
        /// same way, but those are real.
        /// </summary>
        internal static bool IsLink(string folder)
        {
            const uint Junction = 0xA0000003, SymbolicLink = 0xA000000C;
            FoundFile found;
            IntPtr search = FindFirstFileW(folder.StartsWith(@"\\", StringComparison.Ordinal) ? folder : @"\\?\" + folder, out found);
            if (search == InvalidHandle)
                return true; // can't tell, so rather not follow it
            FindClose(search);
            return found.LinkKind == Junction || found.LinkKind == SymbolicLink;
        }

        private static List<string> SplitList(string text)
        {
            return new List<string>(text.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries));
        }

        internal static string Field(ref InfLine line, uint index)
        {
            StringBuilder buffer = new StringBuilder(512);
            uint needed;
            if (SetupGetStringFieldW(ref line, index, buffer, (uint)buffer.Capacity, out needed))
                return buffer.ToString().Trim();
            if (needed <= buffer.Capacity)
                return "";
            buffer = new StringBuilder((int)needed + 1);
            return SetupGetStringFieldW(ref line, index, buffer, (uint)buffer.Capacity, out needed) ? buffer.ToString().Trim() : "";
        }

        /// <summary>The device list Windows would use on this PC, or null if it would use none.</summary>
        internal static string ModelsSection(ref InfLine manufacturerLine)
        {
            StringBuilder buffer = new StringBuilder(512);
            uint needed;
            if (!SetupDiGetActualModelsSectionW(ref manufacturerLine, IntPtr.Zero, buffer, (uint)buffer.Capacity, out needed, IntPtr.Zero))
                return null;
            return buffer.Length == 0 ? null : buffer.ToString();
        }

        /// <summary>
        /// Windows renames an installed file to something like oem12.inf, but keeps a copy under
        /// its first name in the driver store. This returns the path of that copy.
        /// </summary>
        internal static string DriverStorePath(string installedPath)
        {
            StringBuilder buffer = new StringBuilder(1024);
            uint needed;
            return SetupGetInfDriverStoreLocationW(installedPath, IntPtr.Zero, null, buffer, (uint)buffer.Capacity, out needed)
                ? buffer.ToString()
                : "";
        }

        internal static string Explain(int error)
        {
            return new Win32Exception(error).Message.TrimEnd('.', ' ', '\r', '\n');
        }
    }
}
