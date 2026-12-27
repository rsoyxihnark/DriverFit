using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace DriverFit
{
    /// <summary>
    /// What the program remembers: the last folder, the place of its window, and which subfolders
    /// to leave out. Kept next to the program, nowhere else.
    /// </summary>
    internal sealed class Settings
    {
        private static readonly string FilePath =
            Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".settings.txt");

        private static readonly string[] AlwaysIgnored = { "@ QM - Archived", "@  Rollback Station" };

        public string Folder = "";
        public List<string> Ignored = AlwaysIgnored.ToList();
        public Rect Window = Rect.Empty;
        public bool Maximized;

        public static Settings Load()
        {
            Settings settings = new Settings();
            string[] lines;
            try { lines = File.Exists(FilePath) ? File.ReadAllLines(FilePath) : new string[0]; }
            catch (IOException) { return settings; }
            catch (UnauthorizedAccessException) { return settings; }

            bool ownList = false;
            foreach (string line in lines)
            {
                int equals = line.IndexOf('=');
                if (equals < 0)
                    continue;
                string value = line.Substring(equals + 1).Trim();
                switch (line.Substring(0, equals).Trim())
                {
                    case "folder":
                        settings.Folder = value;
                        break;
                    case "window":
                        settings.Window = ReadPlace(value);
                        break;
                    case "ignore":
                        // the first of these lines replaces the usual names, an empty one ignores nothing
                        if (!ownList)
                            settings.Ignored.Clear();
                        ownList = true;
                        if (value.Length > 0)
                            settings.Ignored.Add(value);
                        break;
                    case "maximized":
                        settings.Maximized = value == "yes";
                        break;
                }
            }
            return settings;
        }

        public void Save()
        {
            List<string> lines = new List<string> { "folder=" + Folder };
            if (!Window.IsEmpty)
                lines.Add("window=" + string.Join(" ", new[] { Window.X, Window.Y, Window.Width, Window.Height }
                    .Select(number => Math.Round(number).ToString(CultureInfo.InvariantCulture))));
            lines.Add("maximized=" + (Maximized ? "yes" : "no"));
            lines.AddRange(Ignored.DefaultIfEmpty("").Select(name => "ignore=" + name));

            // not worth an error message: the program works without it
            try { File.WriteAllLines(FilePath, lines); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static Rect ReadPlace(string text)
        {
            double[] numbers = text.Split(' ').Select(part =>
            {
                double number;
                return double.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number) ? number : double.NaN;
            }).ToArray();
            if (numbers.Length != 4 || numbers.Any(double.IsNaN) || numbers[2] < 200 || numbers[3] < 200)
                return Rect.Empty;

            // a screen may have been unplugged since: enough of the window has to be in view to grab it
            Rect place = new Rect(numbers[0], numbers[1], numbers[2], numbers[3]);
            Rect seen = Rect.Intersect(place, new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight));
            return seen.IsEmpty || seen.Width < 200 || seen.Height < 100 || place.Y < SystemParameters.VirtualScreenTop ? Rect.Empty : place;
        }
    }
}
