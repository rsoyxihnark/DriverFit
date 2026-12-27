using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Media;

namespace DriverFit
{
    /// <summary>One line of the list: a device with everything the folder has for it, or a file that fits nothing.</summary>
    public sealed class Row
    {
        // shown by the list
        public ImageSource Icon { get; set; }
        public Brush Square { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string Second { get; set; }
        public string SecondNote { get; set; }
        public string Third { get; set; }
        public string ThirdNote { get; set; }
        public string Label { get; set; }     // the green label, null for none
        public string LabelKind { get; set; } // which side is newer: "folder" or "pc"
        public string LabelHint { get; set; }

        public Standing Standing;
        public List<Fit> Fits = new List<Fit>(); // the newest copy first
        public DriverFile File;                  // only for files that fit nothing
        public Guid Class;
        public string SearchText;
        public string Key;                       // stays the same when the folder is checked again

        public Fit Best
        {
            get { return Fits.Count == 0 ? null : Fits[0]; }
        }

        public string FileName
        {
            get { return File != null ? File.Name : Best.File.Name; }
        }

        /// <summary>The file to show when someone wants to see this row in its folder.</summary>
        public string Path
        {
            get { return File != null ? File.Path : Best.File.Path; }
        }

        /// <summary>Read out by screen readers, and used by the list to jump to a row when letters are typed.</summary>
        public override string ToString()
        {
            return Title + ", " + Subtitle + ", " + Rows.Join(Third, ThirdNote) + (Label == null ? "" : ", " + Label);
        }
    }

    public sealed class Tab
    {
        public string Name;
        public Brush Square;
        public string FirstHeader; // null when the rows are files, which have no device
        public string SecondHeader;
        public string ThirdHeader;
        public List<Row> Rows;
    }

    /// <summary>Turns the findings into the lists the window shows.</summary>
    public static class Rows
    {
        private static readonly Brush Red = Color(0xF0, 0x5D, 0x5E);
        private static readonly Brush Green = Color(0x4C, 0xC3, 0x6C);
        private static readonly Brush Amber = Color(0xE5, 0xA6, 0x3B);
        private static readonly Brush Blue = Color(0x5B, 0x9D, 0xF5);
        private static readonly Brush Violet = Color(0xB1, 0x8A, 0xF0);
        private static readonly Brush Grey = Color(0x7A, 0x7A, 0x84);

        public static List<Tab> Build(Findings findings, int iconPixels)
        {
            List<Row> devices = DeviceRows(findings);
            List<Tab> tabs = new List<Tab>
            {
                DeviceTab("No driver yet", Standing.NoDriver, devices),
                DeviceTab("Newer than yours", Standing.Newer, devices),
                DeviceTab("Older than yours", Standing.Older, devices),
                DeviceTab("Same as yours", Standing.Same, devices),
                new Tab
                {
                    Name = "Not for this PC",
                    Square = Grey,
                    SecondHeader = "Made for",
                    ThirdHeader = "Why not",
                    Rows = findings.Files.Where(file => file.Fits.Count == 0)
                        .OrderBy(file => file.Refusal)
                        .ThenBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(FileRow).ToList()
                },
                DeviceTab("Different driver", Standing.Other, devices)
            };
            if (tabs[0].Rows.Count == 0)
                tabs.RemoveAt(0); // rare enough not to take up space otherwise
            foreach (Row row in tabs.SelectMany(tab => tab.Rows))
                row.Icon = Icons.For(row.Class, iconPixels);
            return tabs;
        }

        private static Tab DeviceTab(string name, Standing standing, List<Row> rows)
        {
            return new Tab
            {
                Name = name,
                Square = SquareFor(standing),
                FirstHeader = "Your device",
                SecondHeader = "Running now",
                ThirdHeader = "In this folder",
                Rows = rows.Where(row => row.Standing == standing).ToList()
            };
        }

        public static Brush SquareFor(Standing standing)
        {
            switch (standing)
            {
                case Standing.NoDriver: return Red;
                case Standing.Newer: return Green;
                case Standing.Older: return Amber;
                case Standing.Same: return Blue;
                default: return Violet;
            }
        }

        private static List<Row> DeviceRows(Findings findings)
        {
            // all copies of one driver for one device make one row
            IEnumerable<List<Fit>> perDevice = findings.Fits
                .GroupBy(fit => fit.Device.Id + "|" + Family(fit.File))
                .Select(group => group
                    .OrderBy(fit => fit.Standing)
                    .ThenByDescending(fit => fit.Release)
                    .ThenBy(fit => fit.File.Path, StringComparer.OrdinalIgnoreCase)
                    .ToList());

            // and devices that are alike in everything shown share it
            return perDevice
                .GroupBy(fits => fits[0].Device.Name + "|" + RunningName(fits[0]) + "|" + string.Join("|", fits.Select(fit => fit.File.Path)))
                .Select(group => DeviceRow(group.First(), group.Count()))
                .OrderBy(row => row.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.Subtitle, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static string Family(DriverFile file)
        {
            string name = file.IsAddOn && file.ExtensionId.Length > 0 ? file.ExtensionId
                : Engine.IsRenamed(file.Name) && file.Catalog.Length > 0 ? file.Catalog
                : file.Name;
            return name.ToUpperInvariant();
        }

        private static string RunningName(Fit fit)
        {
            return fit.Against == null ? "" : fit.Against.Name;
        }

        private static Row DeviceRow(List<Fit> fits, int count)
        {
            Fit best = fits[0];
            Row row = new Row
            {
                Standing = best.Standing,
                Square = SquareFor(best.Standing),
                Class = best.Device.Class,
                Fits = fits,
                Key = best.Device.Id + "|" + Family(best.File),
                Title = best.Device.Name + (count > 1 ? "  \u00D7" + count : ""),
                Subtitle = best.File.Name + (best.File.IsAddOn ? ", an add-on" : ""),
                Second = best.Running == null ? (best.File.IsAddOn ? "Not installed" : "No driver") : VersionText(best.Running),
                SecondNote = best.Running == null ? "" : best.Running.DateText,
                Third = VersionText(best.Release),
                ThirdNote = best.Release.DateText + (fits.Count > 1 ? ", " + fits.Count + " copies" : "")
            };
            row.SearchText = string.Join(" ", fits.SelectMany(fit => new[]
            {
                fit.Device.Name, fit.Description, fit.File.Name, fit.File.Folder, fit.File.Provider,
                fit.Release.Version, fit.MatchedId, RunningName(fit)
            }));
            return row;
        }

        private static string VersionText(Release release)
        {
            return release.Version.Length == 0 ? "No version" : release.Version;
        }

        public static string Text(Release release)
        {
            return Join(VersionText(release), release.DateText);
        }

        private static Row FileRow(DriverFile file)
        {
            Row row = new Row
            {
                File = file,
                Class = file.Class,
                Key = file.Path,
                Square = file.Refusal == Refusal.Unreadable ? Red : Grey,
                Title = file.Name,
                Subtitle = file.Folder,
                Second = file.FirstModel.Length > 0 ? file.FirstModel : "Nothing listed",
                SecondNote = file.ModelCount > 1 ? "and " + (file.ModelCount - 1) + " more"
                    : file.ModelCount == 0 && file.Provider.Length > 0 ? "by " + file.Provider : ""
            };
            switch (file.Refusal)
            {
                case Refusal.Unplugged:
                    row.Third = "Not connected now";
                    row.ThirdNote = file.RefusalDetail;
                    break;
                case Refusal.Excluded:
                    row.Third = "Windows refuses it";
                    row.ThirdNote = "for " + file.RefusalDetail;
                    break;
                case Refusal.NoSuchDevice:
                    row.Third = "You don't have this device";
                    break;
                case Refusal.OtherWindows:
                    row.Third = "For another Windows";
                    break;
                case Refusal.NoDevices:
                    row.Third = "Not a device driver";
                    break;
                default:
                    row.Third = "Can't be read";
                    row.ThirdNote = file.RefusalDetail;
                    break;
            }
            if (file.AgainstInstalled == Standing.Newer || file.AgainstInstalled == Standing.Older)
            {
                bool folder = file.AgainstInstalled == Standing.Newer;
                row.Label = folder ? "Folder is newer" : "PC is newer";
                row.LabelKind = folder ? "folder" : "pc";
                row.LabelHint = "In this folder: " + Text(file.Release) + "\nInstalled on this PC: " + Text(file.Installed.Release);
            }
            row.SearchText = string.Join(" ", file.Name, file.Folder, file.Provider, file.FirstModel, row.Third, row.ThirdNote, row.Label);
            return row;
        }

        /// <summary>Rows as plain text, for the clipboard.</summary>
        public static string ToText(Tab tab, IEnumerable<Row> rows)
        {
            StringBuilder text = new StringBuilder();
            foreach (Row row in rows)
            {
                text.AppendLine(row.Title);
                text.AppendLine("    " + tab.SecondHeader + ": " + Join(row.Second, row.SecondNote));
                if (row.File != null)
                {
                    text.AppendLine("    " + tab.ThirdHeader + ": " + Join(row.Third, row.ThirdNote));
                    if (row.Label != null)
                        text.AppendLine("    " + row.Label + ". " + row.LabelHint.Replace("\n", ". "));
                    text.AppendLine("    " + row.File.Path);
                }
                foreach (Fit fit in row.Fits)
                {
                    text.AppendLine("    " + tab.ThirdHeader + ": " + Join(VersionText(fit.Release), fit.Release.DateText));
                    text.AppendLine("        " + fit.File.Path);
                }
            }
            return text.ToString();
        }

        public static string Join(string text, string note)
        {
            return string.IsNullOrEmpty(note) ? text : string.IsNullOrEmpty(text) ? note : text + ", " + note;
        }

        private static Brush Color(byte red, byte green, byte blue)
        {
            Brush brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(red, green, blue));
            brush.Freeze(); // the lists are built on a background thread
            return brush;
        }
    }
}
