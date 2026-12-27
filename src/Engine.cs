using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace DriverFit
{
    /// <summary>How a driver in the folder compares with what the device runs now. Best news first.</summary>
    public enum Standing
    {
        NoDriver, // the device runs without any driver, this one would give it one
        Newer,    // same driver, newer than the installed one
        Same,     // same driver, same version
        Older,    // same driver, older than the installed one
        Other     // a different driver, or an add-on, that also fits the device
    }

    /// <summary>Why a file fits nothing here. The nearest miss first.</summary>
    public enum Refusal
    {
        None,
        Unplugged,    // fits a device this PC knows, but it is not connected now
        Excluded,     // lists a connected device, but Windows would not use the file for it
        NoSuchDevice, // lists devices, none of them is in this PC
        OtherWindows, // has no device list for this Windows version or processor
        NoDevices,    // is not a device driver
        Unreadable
    }

    /// <summary>A date and a version, compared the way Windows compares them: date first.</summary>
    public sealed class Release : IComparable<Release>
    {
        public readonly DateTime? Date;
        public readonly string Version;
        private readonly long[] parts;

        public Release(DateTime? date, string version)
        {
            Date = date;
            Version = version ?? "";
            parts = new long[4];
            string[] pieces = Version.Split('.');
            for (int i = 0; i < 4 && i < pieces.Length; i++)
                long.TryParse(pieces[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out parts[i]);
        }

        public bool IsKnown
        {
            get { return Date.HasValue || Version.Length > 0; }
        }

        public int CompareTo(Release other)
        {
            int byDate = (Date ?? DateTime.MinValue).CompareTo(other.Date ?? DateTime.MinValue);
            return byDate != 0 ? byDate : CompareVersion(other);
        }

        public int CompareVersion(Release other)
        {
            for (int i = 0; i < 4; i++)
                if (parts[i] != other.parts[i])
                    return parts[i].CompareTo(other.parts[i]);
            return 0;
        }

        public string DateText
        {
            get { return Date.HasValue ? Date.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "no date"; }
        }
    }

    /// <summary>A driver file that Windows has already installed.</summary>
    public sealed class InstalledFile
    {
        public string Name;              // oem12.inf
        public string OriginalName;      // the name it had before Windows renamed it
        public string Provider = "";
        public string Catalog = "";
        public string ExtensionId = "";
        public Guid Class;
        public Release Release = new Release(null, "");
        internal Lazy<string> Contents;

        /// <summary>The same for two files with the same contents. Empty when the file can't be read.</summary>
        public string Fingerprint
        {
            get { return Contents.Value; }
        }
    }

    public sealed class Device
    {
        public string Id;
        public bool Present;
        public uint Problem;
        public List<string> HardwareIds;
        public List<string> CompatibleIds;
        public Guid Class;
        public Release Release;
        public uint Rank;

        // Names and drivers are slow to read, and most devices never meet a file that fits them.
        // So these are only read when asked for.
        internal Lazy<string> NameSource;
        internal Lazy<InstalledFile> DriverSource;
        internal List<Lazy<InstalledFile>> AddOnSources = new List<Lazy<InstalledFile>>();

        public string Name
        {
            get { return NameSource.Value; }
        }

        /// <summary>Null when there is none.</summary>
        public InstalledFile Driver
        {
            get { return DriverSource == null ? null : DriverSource.Value; }
        }

        public IEnumerable<InstalledFile> AddOns
        {
            get { return AddOnSources.Select(source => source.Value); }
        }
    }

    /// <summary>One .inf file found in the folder.</summary>
    public sealed class DriverFile
    {
        public string Path;
        public string Name;
        public string Folder; // relative to the chosen folder, empty at its top
        public string Provider = "";
        public string Catalog = "";
        public string ExtensionId = "";
        public Guid Class;
        public bool IsAddOn;
        public Release Release = new Release(null, "");
        public int ModelCount;
        public string FirstModel = "";
        public Refusal Refusal;
        public string RefusalDetail = "";
        public List<Fit> Fits = new List<Fit>();
        public InstalledFile Installed;   // the newest copy of this driver on the PC, only looked up when nothing fits
        public Standing? AgainstInstalled; // how this file compares with that copy, null when one has no version
        internal Lazy<string> Contents;

        public string Fingerprint
        {
            get { return Contents.Value; }
        }
    }

    /// <summary>One driver file that fits one device.</summary>
    public sealed class Fit
    {
        public DriverFile File;
        public Device Device;
        public Standing Standing;
        public InstalledFile Against; // what it was compared with
        public Release Release;       // what the file has for this device
        public Release Running;       // what the device runs now, null when there is nothing to compare
        public string Description;
        public string MatchedId;
        public bool Identical;        // byte for byte the file that is installed
        public bool WindowsPrefersIt; // Windows would switch to it if it were offered
        public bool Unsigned;         // no valid signature, which Windows rates lowest
    }

    public sealed class Findings
    {
        public string Root;
        public List<DriverFile> Files = new List<DriverFile>();
        public List<string> SkippedFolders = new List<string>(); // could not be opened
        public List<string> IgnoredFolders = new List<string>(); // left out on purpose
        public int LinkedFolders;                                // not followed
        public int DeviceCount;

        public IEnumerable<Fit> Fits
        {
            get { return Files.SelectMany(file => file.Fits); }
        }
    }

    public sealed class Engine
    {
        private const string DeviceGroup = "a45c254e-df1c-4efd-8020-67d146a850e0";
        private const string DriverGroup = "a8b865dd-2e3d-4094-ad97-e593a70c75d6";
        private static readonly Win.PropertyKey Description = new Win.PropertyKey(DeviceGroup, 2);
        private static readonly Win.PropertyKey HardwareIds = new Win.PropertyKey(DeviceGroup, 3);
        private static readonly Win.PropertyKey CompatibleIds = new Win.PropertyKey(DeviceGroup, 4);
        private static readonly Win.PropertyKey ClassId = new Win.PropertyKey(DeviceGroup, 10);
        private static readonly Win.PropertyKey FriendlyName = new Win.PropertyKey(DeviceGroup, 14);
        private static readonly Win.PropertyKey ReportedName = new Win.PropertyKey("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4);
        private static readonly Win.PropertyKey ProblemCode = new Win.PropertyKey("4340a6c5-93fa-4706-972c-7b648008a5a7", 3);
        private static readonly Win.PropertyKey DriverDate = new Win.PropertyKey(DriverGroup, 2);
        private static readonly Win.PropertyKey DriverVersion = new Win.PropertyKey(DriverGroup, 3);
        private static readonly Win.PropertyKey DriverInf = new Win.PropertyKey(DriverGroup, 5);
        private static readonly Win.PropertyKey DriverRank = new Win.PropertyKey(DriverGroup, 14);
        private static readonly Win.PropertyKey AddOnInfs = new Win.PropertyKey(DriverGroup, 20);

        private readonly string windowsInfFolder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        private readonly ConcurrentDictionary<string, Lazy<InstalledFile>> installed =
            new ConcurrentDictionary<string, Lazy<InstalledFile>>(StringComparer.OrdinalIgnoreCase);

        private readonly List<string> ignored;

        /// <param name="ignored">Subfolders with one of these texts in their name are left out.</param>
        public Engine(IEnumerable<string> ignored = null)
        {
            this.ignored = (ignored ?? new string[0]).Select(OneSpace).Where(text => text.Length > 0).ToList();
        }

        /// <summary>
        /// Checks every driver file below a folder. Calls progress with (found so far, 0) while it
        /// looks for files, then with (done, total). The calls come one at a time, from any thread.
        /// </summary>
        public Findings Check(string root, Action<int, int> progress, CancellationToken stop)
        {
            Findings findings = new Findings { Root = root };
            Task<List<Device>> reading = Task.Run(() => ReadDevices()); // takes a while, so it starts first
            Dictionary<string, long> sizes = FindInfFiles(root, findings, progress, stop);
            List<string> paths = sizes.Keys.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
            if (paths.Count == 0)
                return findings;

            List<Device> devices = reading.GetAwaiter().GetResult();
            findings.DeviceCount = devices.Count(device => device.Present);
            Dictionary<string, List<Device>> byId = IndexById(devices);

            // The biggest files first. If one came last, everything else would be done and wait for it.
            int[] order = Enumerable.Range(0, paths.Count).OrderByDescending(i => sizes[paths[i]]).ToArray();
            DriverFile[] files = new DriverFile[paths.Count];
            int done = 0;
            object turn = new object();
            ParallelOptions options = new ParallelOptions
            {
                CancellationToken = stop,
                MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8)
            };
            try
            {
                Parallel.ForEach(Partitioner.Create(order, true), options, i =>
                {
                    files[i] = CheckFile(root, paths[i], byId);
                    lock (turn)
                        progress(++done, paths.Count);
                });
                CompareWithInstalled(files.Where(file => file.Fits.Count == 0 && file.Refusal != Refusal.Unreadable).ToList(), options);
            }
            catch (AggregateException error)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            }
            findings.Files.AddRange(files);
            return findings;
        }

        // ---- the folder -------------------------------------------------------------

        /// <summary>The path and the size of every driver file.</summary>
        private Dictionary<string, long> FindInfFiles(string root, Findings findings, Action<int, int> progress, CancellationToken stop)
        {
            Dictionary<string, long> found = new Dictionary<string, long>();
            Stack<string> waiting = new Stack<string>();
            waiting.Push(root);
            while (waiting.Count > 0)
            {
                stop.ThrowIfCancellationRequested();
                string folder = waiting.Pop();
                int before = found.Count;
                try
                {
                    foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                    {
                        if ((entry.Attributes & FileAttributes.Directory) == 0)
                        {
                            if (entry.Name.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                                found[entry.FullName] = ((FileInfo)entry).Length;
                        }
                        else if (IsIgnored(entry.Name))
                        {
                            findings.IgnoredFolders.Add(entry.FullName);
                        }
                        else if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 && Win.IsLink(entry.FullName))
                        {
                            findings.LinkedFolders++; // can lead out of the folder or in circles
                        }
                        else
                        {
                            waiting.Push(entry.FullName);
                        }
                    }
                }
                catch (Exception error)
                {
                    if (folder == root || !(error is IOException || error is UnauthorizedAccessException))
                        throw;
                    findings.SkippedFolders.Add(folder);
                }
                if (found.Count != before)
                    progress(found.Count, 0);
            }
            return found;
        }

        private bool IsIgnored(string name)
        {
            string plain = OneSpace(name);
            return ignored.Any(text => plain.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>Two spaces in a row are hard to see, so they count as one.</summary>
        private static string OneSpace(string text)
        {
            return string.Join(" ", text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        // ---- the devices ------------------------------------------------------------

        public List<Device> ReadDevices()
        {
            HashSet<string> present = new HashSet<string>(Win.PresentDeviceIds(), StringComparer.OrdinalIgnoreCase);
            List<Device> devices = new List<Device>();
            foreach (string id in Win.AllDeviceIds())
            {
                uint node;
                if (!Win.FindDevice(id, out node))
                    continue;
                Device device = new Device
                {
                    Id = id,
                    Present = present.Contains(id),
                    NameSource = new Lazy<string>(() => ReadName(node)),
                    Problem = Win.NumberProperty(node, ProblemCode),
                    HardwareIds = Win.ListProperty(node, HardwareIds),
                    CompatibleIds = Win.ListProperty(node, CompatibleIds),
                    Class = Win.GuidProperty(node, ClassId),
                    Rank = Win.NumberProperty(node, DriverRank),
                    Release = new Release(Win.DateProperty(node, DriverDate), Win.TextProperty(node, DriverVersion))
                };
                if (device.HardwareIds.Count == 0 && device.CompatibleIds.Count == 0)
                    continue; // nothing a driver could match

                string inf = Win.TextProperty(node, DriverInf);
                if (inf.Length > 0)
                    device.DriverSource = Installed(inf);
                foreach (string addOn in Win.ListProperty(node, AddOnInfs))
                    device.AddOnSources.Add(Installed(addOn));
                devices.Add(device);
            }
            return devices;
        }

        private static string ReadName(uint node)
        {
            foreach (Win.PropertyKey key in new[] { FriendlyName, Description, ReportedName })
            {
                string name = Win.TextProperty(node, key);
                if (name.Length > 0)
                    return name;
            }
            return "Unnamed device";
        }

        private Lazy<InstalledFile> Installed(string name)
        {
            return installed.GetOrAdd(name, key => new Lazy<InstalledFile>(() => ReadInstalled(key)));
        }

        private InstalledFile ReadInstalled(string name)
        {
            string path = Path.Combine(windowsInfFolder, name);
            InstalledFile file = new InstalledFile
            {
                Name = name,
                OriginalName = name,
                Contents = new Lazy<string>(() => Fingerprint(path))
            };
            try
            {
                file.OriginalName = FirstText(Path.GetFileName(Win.DriverStorePath(path)), name);
                using (Inf inf = Inf.Open(path))
                {
                    file.Release = inf.Release;
                    file.Provider = inf.Version("Provider");
                    file.Catalog = inf.Catalog;
                    file.ExtensionId = inf.Version("ExtensionId");
                    Guid.TryParse(inf.Version("ClassGuid"), out file.Class);
                }
            }
            catch (IOException)
            {
                // then its name and what the device itself reports have to do
            }
            return file;
        }

        /// <summary>
        /// A file that fits no connected device can still be another version of a driver that is
        /// installed here, for example for a phone that is not plugged in.
        /// </summary>
        private void CompareWithInstalled(List<DriverFile> files, ParallelOptions options)
        {
            if (files.Count == 0)
                return;
            List<InstalledFile> added = Directory.EnumerateFiles(windowsInfFolder, "oem*.inf")
                .Select(Path.GetFileName).Where(IsRenamed)
                .AsParallel().WithDegreeOfParallelism(options.MaxDegreeOfParallelism).WithCancellation(options.CancellationToken)
                .Select(name => Installed(name).Value).ToList();
            Parallel.ForEach(files, options, file =>
            {
                IEnumerable<InstalledFile> all = added;
                if (!IsRenamed(file.Name) && File.Exists(Path.Combine(windowsInfFolder, file.Name)))
                    all = all.Concat(new[] { Installed(file.Name).Value }); // came with Windows
                // Two lines of one driver can be installed side by side, such as one for Windows 10 and
                // one for Windows 11. Those differ in their class, so the same class comes first.
                file.Installed = all.Where(one => file.IsAddOn ? SameAddOn(one, file) : SameDriver(file, one) && SameMaker(file, one))
                    .OrderByDescending(one => one.Class == file.Class).ThenByDescending(one => one.Release).FirstOrDefault();
                if (file.Installed != null && file.Release.IsKnown && file.Installed.Release.IsKnown)
                    file.AgainstInstalled = Compare(file.Release.CompareTo(file.Installed.Release));
            });
        }

        private static Dictionary<string, List<Device>> IndexById(List<Device> devices)
        {
            Dictionary<string, List<Device>> index = new Dictionary<string, List<Device>>(StringComparer.OrdinalIgnoreCase);
            foreach (Device device in devices)
            {
                foreach (string id in device.HardwareIds.Concat(device.CompatibleIds).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    List<Device> owners;
                    if (!index.TryGetValue(id, out owners))
                        index[id] = owners = new List<Device>();
                    owners.Add(device);
                }
            }
            return index;
        }

        // ---- one driver file ----------------------------------------------------------

        private DriverFile CheckFile(string root, string path, Dictionary<string, List<Device>> byId)
        {
            string folder = Path.GetDirectoryName(path) ?? root;
            DriverFile file = new DriverFile
            {
                Path = path,
                Name = Path.GetFileName(path),
                Folder = folder.Length > root.Length ? folder.Substring(root.Length).Trim('\\') : "",
                Contents = new Lazy<string>(() => Fingerprint(path))
            };

            // device -> the names by which the file lists it
            Dictionary<Device, List<string>> candidates = new Dictionary<Device, List<string>>();
            try
            {
                using (Inf inf = Inf.Open(path))
                {
                    file.Provider = inf.Version("Provider");
                    file.Catalog = inf.Catalog;
                    Guid.TryParse(inf.Version("ClassGuid"), out file.Class);
                    file.ExtensionId = inf.Version("ExtensionId");
                    file.IsAddOn = inf.Version("Class").Equals("Extension", StringComparison.OrdinalIgnoreCase);
                    file.Release = inf.Release;

                    bool listsMakers;
                    foreach (Inf.Model model in inf.Models(out listsMakers))
                    {
                        file.ModelCount++;
                        if (file.FirstModel.Length == 0)
                            file.FirstModel = model.Description;
                        foreach (string id in model.Ids)
                        {
                            List<Device> owners;
                            if (!byId.TryGetValue(id, out owners))
                                continue;
                            foreach (Device owner in owners)
                            {
                                List<string> ids;
                                if (!candidates.TryGetValue(owner, out ids))
                                    candidates[owner] = ids = new List<string>();
                                ids.Add(id);
                            }
                        }
                    }
                    if (file.ModelCount == 0)
                        file.Refusal = listsMakers ? Refusal.OtherWindows : Refusal.NoDevices;
                }
            }
            catch (IOException error)
            {
                file.Refusal = Refusal.Unreadable;
                file.RefusalDetail = error.Message;
                return file;
            }

            List<string> unplugged = new List<string>(), excluded = new List<string>();
            foreach (KeyValuePair<Device, List<string>> candidate in candidates)
            {
                if (!candidate.Key.Present)
                {
                    unplugged.Add(candidate.Key.Name);
                    continue;
                }
                // Windows has the last word, because a file can also exclude devices. Only for
                // add-ons it gives no answer here, so for those the matching name decides.
                WindowsAnswer answer = AskWindows(candidate.Key.Id, path);
                if (answer == null && file.IsAddOn)
                    answer = new WindowsAnswer { Description = file.FirstModel, Rank = uint.MaxValue };
                if (answer != null)
                    file.Fits.Add(Judge(file, candidate.Key, candidate.Value, answer));
                else
                    excluded.Add(candidate.Key.Name);
            }

            if (file.Fits.Count == 0 && file.Refusal == Refusal.None)
            {
                List<string> nearest = excluded.Count > 0 ? excluded : unplugged;
                file.Refusal = excluded.Count > 0 ? Refusal.Excluded : unplugged.Count > 0 ? Refusal.Unplugged : Refusal.NoSuchDevice;
                file.RefusalDetail = nearest.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).FirstOrDefault() ?? "";
            }
            return file;
        }

        private static Fit Judge(DriverFile file, Device device, List<string> ids, WindowsAnswer answer)
        {
            Fit fit = new Fit
            {
                File = file,
                Device = device,
                Description = answer.Description,
                Release = file.Release,
                // the device lists its names from the most exact to the most general
                MatchedId = device.HardwareIds.Concat(device.CompatibleIds).First(
                    id => ids.Contains(id, StringComparer.OrdinalIgnoreCase)),
                Standing = Standing.Other
            };

            if (file.IsAddOn)
            {
                fit.Against = device.AddOns.FirstOrDefault(addOn => SameAddOn(addOn, file));
                if (fit.Against != null)
                {
                    fit.Running = fit.Against.Release;
                    fit.Standing = Compare(fit.Release.CompareTo(fit.Running));
                }
            }
            else if (device.Driver == null)
            {
                fit.Standing = Standing.NoDriver;
                fit.WindowsPrefersIt = true;
            }
            else
            {
                fit.Against = device.Driver;
                // A file can give single devices another version than the one at its top. Windows knows
                // which one counts. When both agree, the maker's own way of writing it is kept.
                if (answer.Release.CompareTo(file.Release) != 0)
                    fit.Release = answer.Release;
                fit.Running = device.Release.Version.Length == 0 || device.Release.CompareTo(fit.Against.Release) == 0
                    ? fit.Against.Release : device.Release;

                int age = fit.Release.CompareTo(fit.Running);
                if (SameDriver(file, device.Driver))
                    fit.Standing = Compare(age);
                fit.Unsigned = answer.Rank >= 0x80000000;
                // Windows takes the lower rank; only for equal ranks does it look at the age
                fit.WindowsPrefersIt = answer.Rank < device.Rank || (answer.Rank == device.Rank && age > 0);
            }

            // files with different versions can't have the same contents, so most needn't be compared
            fit.Identical = fit.Against != null && file.Release.CompareTo(fit.Against.Release) == 0
                && file.Fingerprint.Length > 0 && file.Fingerprint == fit.Against.Fingerprint;
            if (fit.Identical)
                fit.Standing = Standing.Same;
            return fit;
        }

        private static bool SameDriver(DriverFile file, InstalledFile running)
        {
            if (!IsRenamed(file.Name) && !IsRenamed(running.OriginalName))
                return file.Name.Equals(running.OriginalName, StringComparison.OrdinalIgnoreCase);
            return file.Catalog.Length > 0
                && file.Catalog.Equals(running.Catalog, StringComparison.OrdinalIgnoreCase)
                && file.Provider.Equals(running.Provider, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Without a device in common, the same file name alone could be a coincidence.</summary>
        private static bool SameMaker(DriverFile file, InstalledFile one)
        {
            return file.Provider.Trim().Equals(one.Provider.Trim(), StringComparison.OrdinalIgnoreCase)
                || (file.Catalog.Length > 0 && file.Catalog.Equals(one.Catalog, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// True for names like oem12.inf. Windows gives them out in the order of installation, so a
        /// file copied out of C:\Windows\INF no longer has a name that says what it is.
        /// </summary>
        public static bool IsRenamed(string name)
        {
            return name.Length > 7 && name.StartsWith("oem", StringComparison.OrdinalIgnoreCase)
                && name.Skip(3).Take(name.Length - 7).All(char.IsDigit);
        }

        private static bool SameAddOn(InstalledFile addOn, DriverFile file)
        {
            return file.ExtensionId.Length > 0
                ? addOn.ExtensionId.Equals(file.ExtensionId, StringComparison.OrdinalIgnoreCase)
                : addOn.OriginalName.Equals(file.Name, StringComparison.OrdinalIgnoreCase);
        }

        private static Standing Compare(int age)
        {
            return age > 0 ? Standing.Newer : age < 0 ? Standing.Older : Standing.Same;
        }

        // ---- asking Windows itself ------------------------------------------------------

        public sealed class WindowsAnswer
        {
            public string Description;
            public Release Release;
            public uint Rank;
        }

        /// <summary>
        /// Has Windows compare one driver file with one device, as it does before installing.
        /// Nothing gets installed. Returns null when Windows would refuse the file.
        /// </summary>
        public static WindowsAnswer AskWindows(string deviceId, string infPath)
        {
            const uint OnlyThisFile = 0x00010000;
            const uint AlsoUnlisted = 0x00000800;
            const uint Compatible = 2;

            IntPtr set = Win.SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == Win.InvalidHandle)
                return null;
            try
            {
                Win.DeviceData device = new Win.DeviceData();
                device.Size = Marshal.SizeOf(typeof(Win.DeviceData));
                if (!Win.SetupDiOpenDeviceInfoW(set, deviceId, IntPtr.Zero, 0, ref device))
                    return null;

                Win.InstallParams options = new Win.InstallParams();
                options.Size = Marshal.SizeOf(typeof(Win.InstallParams));
                if (!Win.SetupDiGetDeviceInstallParamsW(set, ref device, ref options))
                    return null;
                options.Flags |= OnlyThisFile;
                options.FlagsEx |= AlsoUnlisted;
                options.DriverPath = infPath;
                if (!Win.SetupDiSetDeviceInstallParamsW(set, ref device, ref options)
                    || !Win.SetupDiBuildDriverInfoList(set, ref device, Compatible))
                    return null;

                WindowsAnswer best = null;
                for (uint index = 0; ; index++)
                {
                    Win.DriverData driver = new Win.DriverData();
                    driver.Size = Marshal.SizeOf(typeof(Win.DriverData));
                    if (!Win.SetupDiEnumDriverInfoW(set, ref device, Compatible, index, ref driver))
                        break;
                    Win.DriverParams details = new Win.DriverParams();
                    details.Size = Marshal.SizeOf(typeof(Win.DriverParams));
                    if (!Win.SetupDiGetDriverInstallParamsW(set, ref device, ref driver, ref details))
                        continue;
                    if (best == null || details.Rank < best.Rank)
                        best = new WindowsAnswer
                        {
                            Description = driver.Description,
                            Release = new Release(Win.Date(driver.DateLow, driver.DateHigh), Win.VersionText(driver.Version)),
                            Rank = details.Rank
                        };
                }
                Win.SetupDiDestroyDriverInfoList(set, ref device, Compatible);
                return best;
            }
            finally
            {
                Win.SetupDiDestroyDeviceInfoList(set);
            }
        }

        // ---- helpers ----------------------------------------------------------------------

        private static string Fingerprint(string path)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 hash = SHA256.Create())
                    return BitConverter.ToString(hash.ComputeHash(stream));
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        private static string FirstText(params string[] texts)
        {
            return texts.FirstOrDefault(text => !string.IsNullOrEmpty(text)) ?? "";
        }
    }

    /// <summary>A driver file, read by Windows' own reader so that no rule has to be re-invented here.</summary>
    internal sealed class Inf : IDisposable
    {
        internal sealed class Model
        {
            public string Description;
            public List<string> Ids;
        }

        private readonly IntPtr handle;

        private Inf(IntPtr handle)
        {
            this.handle = handle;
        }

        public static Inf Open(string path)
        {
            const uint ModernStyle = 2;
            const int NotAnInf = unchecked((int)0xE0000100);
            const int FirstMistake = unchecked((int)0xE0000000), LastMistake = unchecked((int)0xE0000003);
            const int PathTooLong = 206, PathOverflow = 111;
            uint line;
            IntPtr handle = Win.SetupOpenInfFileW(path, null, ModernStyle, out line);
            if (handle != Win.InvalidHandle)
                return new Inf(handle);

            int error = Marshal.GetLastWin32Error();
            if (error == NotAnInf)
                throw new IOException("It isn't a Windows driver file");
            if (error >= FirstMistake && error <= LastMistake)
                throw new IOException(line > 0 ? "Its contents are damaged at line " + line : "Its contents are damaged");
            if (error == PathTooLong || error == PathOverflow)
                throw new IOException("Its path is too long");
            throw new IOException(Win.Explain(error));
        }

        public void Dispose()
        {
            Win.SetupCloseInfFile(handle);
        }

        public string Version(string key)
        {
            Win.InfLine line;
            return Win.SetupFindFirstLineW(handle, "Version", key, out line) ? Win.Field(ref line, 1) : "";
        }

        /// <summary>The name of the file that holds the signature. Unlike the .inf, it is never renamed.</summary>
        public string Catalog
        {
            get
            {
                string plain = Version("CatalogFile");
                return plain.Length > 0 ? plain : Version("CatalogFile.NTamd64");
            }
        }

        public Release Release
        {
            get
            {
                Win.InfLine line;
                if (!Win.SetupFindFirstLineW(handle, "Version", "DriverVer", out line))
                    return new Release(null, "");
                DateTime date;
                bool hasDate = DateTime.TryParseExact(Win.Field(ref line, 1).Replace('-', '/'), "M/d/yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
                return new Release(hasDate ? date : (DateTime?)null, Win.Field(ref line, 2));
            }
        }

        /// <summary>The devices listed for this PC's Windows version and processor.</summary>
        public List<Model> Models(out bool listsMakers)
        {
            List<Model> models = new List<Model>();
            HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Win.InfLine maker;
            listsMakers = Win.SetupFindFirstLineW(handle, "Manufacturer", null, out maker);
            for (bool more = listsMakers; more; )
            {
                string section = Win.ModelsSection(ref maker);
                Win.InfLine line;
                if (section != null && done.Add(section) && Win.SetupFindFirstLineW(handle, section, null, out line))
                {
                    do
                    {
                        Model model = new Model { Description = Win.Field(ref line, 0), Ids = new List<string>() };
                        uint count = Win.SetupGetFieldCount(ref line);
                        for (uint index = 2; index <= count; index++)
                        {
                            string id = Win.Field(ref line, index);
                            if (id.Length > 0)
                                model.Ids.Add(id);
                        }
                        if (model.Ids.Count > 0)
                            models.Add(model);
                    }
                    while (Next(ref line));
                }
                more = Next(ref maker);
            }
            return models;
        }

        private static bool Next(ref Win.InfLine line)
        {
            Win.InfLine next;
            if (!Win.SetupFindNextLine(ref line, out next))
                return false;
            line = next;
            return true;
        }
    }
}
