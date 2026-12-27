using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;

namespace DriverFit
{
    /// <summary>
    /// Compares DriverFit's findings with Windows' own answer for every device and every file in
    /// a folder. That is slow, so it is a separate tool, and test.cmd runs it in several parts
    /// at the same time.
    ///   CrossCheck.exe "folder"         prints the findings
    ///   CrossCheck.exe "folder" 2 6     compares part 2 of 6 with Windows
    /// </summary>
    internal static class CrossCheck
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Engine engine = new Engine();
            Stopwatch watch = Stopwatch.StartNew();
            Findings findings = engine.Check(args[0].TrimEnd('\\'), (done, total) => { }, CancellationToken.None);
            if (args.Length == 3)
                return Compare(engine, findings, int.Parse(args[1]), int.Parse(args[2]));

            Console.WriteLine("Checked {0} files against {1} devices in {2} ms",
                findings.Files.Count, findings.DeviceCount, watch.ElapsedMilliseconds);
            Print(findings);
            return 0;
        }

        private static int Compare(Engine engine, Findings findings, int part, int parts)
        {
            Stopwatch watch = Stopwatch.StartNew();
            List<Device> devices = engine.ReadDevices().Where(device => device.Present).ToList();
            int pairs = 0, addOns = 0, wrong = 0;
            for (int i = 0; i < findings.Files.Count; i++)
            {
                DriverFile file = findings.Files[i];
                HashSet<string> mine = new HashSet<string>(file.Fits.Select(fit => fit.Device.Id), StringComparer.OrdinalIgnoreCase);
                // every part takes some devices of every file, because a few files are far slower than the rest
                for (int j = (i + part) % parts; j < devices.Count; j += parts)
                {
                    Device device = devices[j];
                    bool windows;
                    if (file.IsAddOn)
                    {
                        // Windows gives no list for add-ons, but it does say which ones a device runs
                        windows = device.AddOns.Any(addOn => addOn.Fingerprint == file.Fingerprint);
                        if (!windows)
                            continue;
                        addOns++;
                    }
                    else
                    {
                        windows = Engine.AskWindows(device.Id, file.Path) != null;
                        pairs++;
                    }
                    if (windows == mine.Contains(device.Id))
                        continue;
                    wrong++;
                    Console.WriteLine("DIFFERENT: {0} / {1}: Windows says {2}", file.Path, device.Id, windows ? "fits" : "does not fit");
                }
            }
            Console.WriteLine("part {0}: {1} pairs and {2} running add-ons, {3} different, {4} s",
                part, pairs, addOns, wrong, watch.ElapsedMilliseconds / 1000);
            return wrong == 0 ? 0 : 1;
        }

        private static void Print(Findings findings)
        {
            foreach (IGrouping<Standing, Fit> group in findings.Fits.GroupBy(fit => fit.Standing).OrderBy(group => group.Key))
            {
                Console.WriteLine("\n[{0}] {1}", group.Key, group.Count());
                foreach (Fit fit in group.OrderBy(fit => fit.Device.Name))
                    Console.WriteLine("  {0} | {1} {2} {3}{4} | runs {5} {6} {7}{8}{9}",
                        fit.Device.Name, fit.File.Name, fit.Release.Version, fit.Release.DateText,
                        fit.File.IsAddOn ? " ADD-ON" : "", fit.Against == null ? "-" : fit.Against.OriginalName,
                        fit.Running == null ? "" : fit.Running.Version,
                        fit.Running == null ? "" : fit.Running.DateText,
                        fit.Identical ? " IDENTICAL" : "", fit.WindowsPrefersIt ? " PREFERRED" : "");
            }
            foreach (IGrouping<Refusal, DriverFile> group in findings.Files.Where(file => file.Fits.Count == 0).GroupBy(file => file.Refusal))
            {
                Console.WriteLine("\n[{0}] {1}", group.Key, group.Count());
                foreach (DriverFile file in group)
                    Console.WriteLine("  {0} | {1} models | {2} | {3}", file.Name, file.ModelCount, file.FirstModel, file.RefusalDetail);
            }
        }
    }
}
