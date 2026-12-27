using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DriverFit
{
    /// <summary>The window: its layout comes from MainWindow.xaml, its behaviour from here.</summary>
    internal sealed class MainWindow
    {
        /// <summary>A list together with what the window shows for it.</summary>
        private sealed class TabView
        {
            public Tab Tab;
            public RadioButton Button;
            public TextBlock Count;
            public Border Piece;    // its part of the overview, null when the list is empty
            public List<Row> Shown; // what the search leaves
        }

        private const double NarrowWidth = 1020; // below this, the details move under the list
        private const double RowIcon = 22, TitleIcon = 32;

        public readonly Window Window;

        private readonly TextBox folderBox, searchBox;
        private readonly Button chooseButton, checkButton, copyButton, clearButton, firstHeader, fileHeader, thirdHeader;
        private readonly TextBlock headline, subline, secondHeader, emptyNote, dropPath;
        private readonly Border progressTrack, progressBar, detailCard, dropArea;
        private readonly StackPanel detail, empty, elsewhere;
        private readonly WrapPanel tabPanel;
        private readonly ScrollViewer detailScroll;
        private readonly Grid results, waiting, welcome, overview, strip, searchArea;
        private readonly ColumnDefinition sideColumn, waitingSide;
        private readonly RowDefinition belowRow;
        private readonly ListBox list;

        private readonly Settings settings = Settings.Load();
        private readonly bool animate = SystemParameters.ClientAreaAnimation;

        private List<TabView> tabs = new List<TabView>();
        private TabView current;
        private Row detailed;                 // the row the details belong to
        private string checkedFolder;         // the one the lists belong to
        private CancellationTokenSource stop; // not null while a check runs
        private bool filling;                 // the list is being replaced, so its selection means nothing
        private int copies;

        public MainWindow(string startFolder)
        {
            using (Stream layout = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
            using (StreamReader reader = new StreamReader(layout))
            {
                string xaml = reader.ReadToEnd();
                if (!animate)
                    xaml = xaml.Replace(">0:0:0.14<", ">0:0:0<");
                Window = (Window)XamlReader.Parse(xaml);
            }

            folderBox = Find<TextBox>("FolderBox");
            searchBox = Find<TextBox>("SearchBox");
            chooseButton = Find<Button>("ChooseButton");
            checkButton = Find<Button>("CheckButton");
            copyButton = Find<Button>("CopyButton");
            clearButton = Find<Button>("ClearButton");
            headline = Find<TextBlock>("Headline");
            subline = Find<TextBlock>("Subline");
            firstHeader = Find<Button>("FirstHeader");
            fileHeader = Find<Button>("FileHeader");
            secondHeader = Find<TextBlock>("SecondHeader");
            thirdHeader = Find<Button>("ThirdHeader");
            emptyNote = Find<TextBlock>("EmptyNote");
            dropPath = Find<TextBlock>("DropPath");
            progressTrack = Find<Border>("ProgressTrack");
            progressBar = Find<Border>("ProgressBar");
            detailCard = Find<Border>("DetailCard");
            dropArea = Find<Border>("DropArea");
            detail = Find<StackPanel>("Detail");
            empty = Find<StackPanel>("Empty");
            elsewhere = Find<StackPanel>("Elsewhere");
            tabPanel = Find<WrapPanel>("Tabs");
            detailScroll = Find<ScrollViewer>("DetailScroll");
            results = Find<Grid>("Results");
            waiting = Find<Grid>("Waiting");
            welcome = Find<Grid>("Welcome");
            overview = Find<Grid>("Overview");
            strip = Find<Grid>("Strip");
            searchArea = Find<Grid>("SearchArea");
            sideColumn = Find<ColumnDefinition>("SideColumn");
            waitingSide = Find<ColumnDefinition>("WaitingSide");
            belowRow = Find<RowDefinition>("BelowRow");
            list = Find<ListBox>("List");
            Find<ItemsControl>("Shapes").ItemsSource = new int[20];

            Window.Icon = LoadIcon();
            Window.SourceInitialized += delegate { PrepareFrame(); };
            Window.Closing += delegate { RememberPlace(); };
            Window.SizeChanged += delegate { Reflow(); };
            Window.PreviewKeyDown += OnKey;
            Window.PreviewDragOver += OnDragOver;
            Window.PreviewDragLeave += delegate { dropArea.Visibility = Visibility.Collapsed; };
            Window.PreviewDrop += OnDrop;
            chooseButton.Click += delegate { ChooseFolder(); };
            welcome.MouseLeftButtonUp += delegate { ChooseFolder(); };
            checkButton.Click += delegate { CheckOrStop(); };
            copyButton.Click += delegate { Copy(current.Shown); };
            clearButton.Click += delegate { searchBox.Text = ""; searchBox.Focus(); };
            firstHeader.Click += delegate { SortBy(false); };
            thirdHeader.Click += delegate { SortBy(false); };
            fileHeader.Click += delegate { SortBy(true); };
            folderBox.TextChanged += delegate { NameCheckButton(); };
            searchBox.TextChanged += delegate { Search(); };
            list.SelectionChanged += delegate { if (!filling) ShowDetail(list.SelectedItem as Row); };
            list.MouseDoubleClick += OnDoubleClick;
            Find<MenuItem>("ShowItem").Click += delegate { ShowSelected(); };
            Find<MenuItem>("CopyItem").Click += delegate { CopySelected(); };
            EventManager.RegisterClassHandler(typeof(TextBlock), UIElement.MouseEnterEvent, new MouseEventHandler(OfferWholeText));

            PlaceWindow();
            NameCheckButton();
            ShowMessage("Which of these drivers fit this PC?",
                "Choose a folder of drivers. Every subfolder is included, and nothing gets installed or changed.");

            string folder = startFolder ?? settings.Folder;
            if (folder.Length > 0 && (startFolder != null || Directory.Exists(folder)))
            {
                folderBox.Text = folder;
                Window.Loaded += delegate { Check(); };
            }
        }

        private bool Busy
        {
            get { return stop != null; }
        }

        // ---- checking a folder ----------------------------------------------------------

        private void CheckOrStop()
        {
            if (Busy)
                stop.Cancel();
            else
                Check();
        }

        private async void Check()
        {
            if (Busy || folderBox.Text.Trim().Length == 0)
                return;

            string folder;
            try
            {
                folder = CleanPath(folderBox.Text);
            }
            catch (Exception error)
            {
                // not a path at all, such as one with a question mark in it
                if (!(error is ArgumentException || error is NotSupportedException || error is IOException))
                    throw;
                ShowMessage("This isn't a folder", folderBox.Text.Trim());
                return;
            }
            if (!Directory.Exists(folder))
            {
                ShowMessage("This folder doesn't exist", folder);
                return;
            }
            folderBox.Text = folder;

            // the lists of the same folder stay in sight while it is checked again
            bool again = results.IsVisible && SameFolder(folder, checkedFolder);
            string oldHeadline = headline.Text, oldSubline = subline.Text;
            stop = new CancellationTokenSource();
            ShowBusy(true);
            headline.Text = "Looking for driver files\u2026";
            subline.Text = folder;
            Show(again ? results : waiting);

            Progress<int[]> progress = new Progress<int[]>(ShowProgress);
            CancellationToken token = stop.Token;
            int iconPixels = (int)Math.Round(RowIcon * VisualTreeHelper.GetDpi(Window).DpiScaleX);
            try
            {
                Findings findings = null;
                List<Tab> built = await Task.Run(() =>
                {
                    long last = 0;
                    Stopwatch watch = Stopwatch.StartNew();
                    findings = new Engine(settings.Ignored).Check(folder, (done, total) =>
                    {
                        // the screen can't show more than this anyway
                        if (done != total && watch.ElapsedMilliseconds - last < 15)
                            return;
                        last = watch.ElapsedMilliseconds;
                        ((IProgress<int[]>)progress).Report(new[] { done, total });
                    }, token);
                    return Rows.Build(findings, iconPixels);
                });
                stop = null;
                ShowBusy(false);
                settings.Folder = folder;
                settings.Save();
                ShowFindings(findings, built, again);
            }
            catch (OperationCanceledException)
            {
                stop = null;
                ShowBusy(false);
                if (again)
                {
                    headline.Text = oldHeadline;
                    subline.Text = oldSubline;
                    Show(results);
                }
                else
                {
                    ShowMessage("Stopped", "This folder wasn't checked to the end.");
                }
            }
            catch (Exception error)
            {
                stop = null;
                ShowBusy(false);
                ShowMessage("This folder couldn't be checked", error.Message);
            }
        }

        /// <summary>Accepts quotes, forward slashes, %variables%, and a driver file instead of its folder.</summary>
        private static string CleanPath(string text)
        {
            string path = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"').Trim());
            if (path.EndsWith(":", StringComparison.Ordinal))
                path += "\\"; // D: alone would mean the folder last used on that drive
            path = Path.GetFullPath(path);
            if (File.Exists(path))
                path = Path.GetDirectoryName(path);
            return path.Length > 3 ? path.TrimEnd('\\') : path;
        }

        private static bool SameFolder(string one, string other)
        {
            return string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
        }

        private void ShowBusy(bool busy)
        {
            NameCheckButton();
            chooseButton.IsEnabled = searchArea.IsEnabled = tabPanel.IsEnabled = strip.IsEnabled = results.IsHitTestVisible = !busy;
            folderBox.IsReadOnly = busy;
            strip.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            progressTrack.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            progressBar.BeginAnimation(FrameworkElement.WidthProperty, null);
            progressBar.Width = 0;
            Fade(results, busy ? 0.4 : 1, 150);

            waiting.BeginAnimation(UIElement.OpacityProperty, null);
            if (busy && animate)
                waiting.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.5, TimeSpan.FromMilliseconds(700))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                });
        }

        private void NameCheckButton()
        {
            string text = folderBox.Text.Trim().TrimEnd('\\');
            checkButton.Content = Busy ? "Stop"
                : checkedFolder != null && SameFolder(text, checkedFolder.TrimEnd('\\')) ? "Check again" : "Check";
            checkButton.Tag = Busy ? "\uE711" : "\uE72C";
            checkButton.ToolTip = Busy ? "Esc" : "F5";
            checkButton.IsEnabled = Busy || text.Length > 0;
        }

        private void ShowProgress(int[] state)
        {
            if (!Busy)
                return; // a late report from a check that is over
            int done = state[0], total = state[1];
            if (total == 0)
            {
                headline.Text = "Looking for driver files\u2026 " + done + " found";
                return;
            }
            headline.Text = "Checking driver file " + Math.Min(done + 1, total) + " of " + total;
            double width = progressTrack.ActualWidth * done / total;
            if (animate)
                progressBar.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(width, TimeSpan.FromMilliseconds(120)));
            else
                progressBar.Width = width;
        }

        // ---- what fills the window --------------------------------------------------------

        private void Show(Grid part)
        {
            foreach (Grid each in new[] { welcome, waiting, results })
                each.Visibility = each == part ? Visibility.Visible : Visibility.Collapsed;
            searchArea.Visibility = part == results ? Visibility.Visible : Visibility.Collapsed;
            // hidden tabs keep their place, so that nothing moves when the lists appear
            tabPanel.Visibility = part == results ? Visibility.Visible : part == waiting ? Visibility.Hidden : Visibility.Collapsed;
            overview.Visibility = part == welcome ? Visibility.Collapsed : Visibility.Visible;
        }

        public void ShowMessage(string title, string text)
        {
            headline.Text = title;
            subline.Text = text;
            Show(welcome);
        }

        private void ShowFindings(Findings findings, List<Tab> built, bool again)
        {
            checkedFolder = findings.Root;
            NameCheckButton();
            if (findings.Files.Count == 0)
            {
                ShowMessage("There are no driver files in this folder",
                    "Driver files end in .inf. If yours are still inside a .zip, .cab or .exe, unpack it first." + Skipped(findings));
                return;
            }

            int fitting = findings.Files.Count(file => file.Fits.Count > 0);
            int others = findings.Files.Count(file => file.AgainstInstalled == Standing.Newer);
            headline.Text = Verdict(findings, others > 0);
            subline.Text = string.Format("{0} checked against the {1} devices in this PC. {2}{3}.{4}",
                Count(findings.Files.Count, "driver file"), findings.DeviceCount,
                fitting == 0 ? "None fit" : fitting == 1 ? "1 fits" : fitting + " fit",
                others == 0 ? "" : (fitting == 0 ? ", but " + others : ", and " + others + " of the rest")
                    + (others == 1 ? " is" : " are") + " newer than the installed copy",
                Skipped(findings));

            // after checking the same folder again, everything stays where it was
            string tabName = again && current != null ? current.Tab.Name : null;
            string rowKey = again && list.SelectedItem != null ? ((Row)list.SelectedItem).Key : null;
            bool searching = searchBox.IsKeyboardFocused;

            tabs = built.Select(MakeTab).ToList();
            tabPanel.Children.Clear();
            foreach (TabView view in tabs)
                tabPanel.Children.Add(view.Button);
            FillStrip();
            detailed = null;
            current = null;
            if (!again)
                searchBox.Text = "";
            Filter();
            Show(results);

            TabView first = tabs.FirstOrDefault(view => view.Tab.Name == tabName && view.Tab.Rows.Count > 0)
                ?? tabs.First(view => view.Tab.Rows.Count > 0);
            Open(first, rowKey);
            if (!searching)
                FocusRow();
        }

        private static string Verdict(Findings findings, bool newerForOthers)
        {
            int missing = Devices(findings, Standing.NoDriver);
            int newer = Devices(findings, Standing.Newer);
            if (missing > 0)
                return missing == 1 ? "One device has no driver, and this folder has one for it"
                                    : missing + " devices have no driver, and this folder has one for them";
            if (newer > 0)
                return newer == 1 ? "One device could get a newer driver from this folder"
                                  : newer + " devices could get a newer driver from this folder";
            if (!findings.Fits.Any())
                return "Nothing in this folder is for this PC";
            return newerForOthers ? "Nothing newer for the devices connected now" : "Nothing in this folder is newer than what you run";
        }

        private static int Devices(Findings findings, Standing standing)
        {
            return findings.Fits.Where(fit => fit.Standing == standing).Select(fit => fit.Device.Id).Distinct().Count();
        }

        private static string Skipped(Findings findings)
        {
            string text = "";
            List<string> ignored = findings.IgnoredFolders.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (ignored.Count > 3)
                text += " " + ignored.Count + " subfolders were ignored.";
            else if (ignored.Count > 0)
                text += " Ignored: " + string.Join(", ", ignored.Select(name => "\u201C" + name + "\u201D")) + ".";
            if (findings.SkippedFolders.Count > 0)
                text += " " + Count(findings.SkippedFolders.Count, "subfolder") + " couldn't be opened.";
            if (findings.LinkedFolders > 0)
                text += " " + Count(findings.LinkedFolders, "linked folder") + (findings.LinkedFolders == 1 ? " was" : " were") + " left out.";
            return text;
        }

        // ---- tabs and overview --------------------------------------------------------------

        private TabView MakeTab(Tab tab)
        {
            TabView view = new TabView { Tab = tab, Count = new TextBlock { Margin = new Thickness(8, 0, 0, 0) } };
            StackPanel content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Square(tab.Square));
            content.Children.Add(new TextBlock { Text = tab.Name });
            content.Children.Add(view.Count);
            view.Button = new RadioButton
            {
                Content = content,
                Style = (Style)Window.FindResource("Tab"),
                Margin = new Thickness(0, 0, TabGap, 0)
            };
            view.Button.Checked += delegate { if (current != view) Open(view, null); };
            return view;
        }

        private void FillStrip()
        {
            strip.Children.Clear();
            strip.ColumnDefinitions.Clear();
            foreach (TabView each in tabs.Where(tab => tab.Tab.Rows.Count > 0))
            {
                TabView view = each;
                view.Piece = new Border
                {
                    Background = view.Tab.Square,
                    CornerRadius = new CornerRadius(3),
                    Height = 6,
                    Margin = new Thickness(strip.Children.Count == 0 ? 0 : 1.5, 0, 1.5, 0)
                };
                Border target = new Border // taller than what is seen, so that it is easy to hit
                {
                    Child = view.Piece,
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    ToolTip = view.Tab.Name + ": " + view.Tab.Rows.Count
                };
                target.MouseLeftButtonUp += delegate { view.Button.IsChecked = true; };
                Grid.SetColumn(target, strip.Children.Count);
                strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(view.Tab.Rows.Count, GridUnitType.Star), MinWidth = 10 });
                strip.Children.Add(target);
            }
            if (!animate)
                return;
            ScaleTransform grow = new ScaleTransform(0, 1);
            strip.RenderTransform = grow;
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }

        private void Open(TabView view, string rowKey)
        {
            current = view;
            view.Button.IsChecked = true;
            firstHeader.Content = view.Tab.FirstHeader;
            secondHeader.Text = view.Tab.SecondHeader;
            thirdHeader.Content = view.Tab.ThirdHeader;
            MarkOrder();
            foreach (TabView each in tabs.Where(tab => tab.Piece != null))
                Fade(each.Piece, each == view ? 1 : 0.4, 150);
            ShowRows(rowKey);
        }

        private void NextTab(int step)
        {
            int index = tabs.IndexOf(current);
            for (int tries = 0; tries < tabs.Count; tries++)
            {
                index = (index + step + tabs.Count) % tabs.Count;
                if (tabs[index].Button.IsEnabled)
                {
                    tabs[index].Button.IsChecked = true;
                    FocusRow();
                    return;
                }
            }
        }

        // ---- the list ---------------------------------------------------------------------

        private void Search()
        {
            clearButton.Visibility = searchBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (current == null)
                return;
            Row selected = list.SelectedItem as Row;
            Filter();
            ShowRows(selected == null ? null : selected.Key);
        }

        /// <summary>Applies the search to every list, so that the tabs can tell where the matches are.</summary>
        private void Filter()
        {
            string[] words = searchBox.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (TabView view in tabs)
            {
                view.Shown = InOrder(view.Tab.Rows.Where(row => words.All(
                    word => row.SearchText.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0)));
                view.Count.Text = view.Shown.Count.ToString(CultureInfo.InvariantCulture);
                view.Button.IsEnabled = view.Shown.Count > 0 || view == current;
                AutomationProperties.SetName(view.Button, view.Tab.Name + ", " + view.Shown.Count);
            }
        }

        private List<Row> InOrder(IEnumerable<Row> rows)
        {
            if (settings.ByFile)
                rows = rows.OrderBy(row => row.FileName, StringComparer.CurrentCultureIgnoreCase);
            if (settings.Reversed)
                rows = rows.Reverse();
            // rows with a green label always come first, and both parts keep the order from above
            return rows.OrderBy(row => row.Label == null).ToList();
        }

        /// <summary>Sorts every list by file name or in its usual order. A second click turns the order around.</summary>
        private void SortBy(bool file)
        {
            settings.Reversed = settings.ByFile == file && !settings.Reversed;
            settings.ByFile = file;
            Row selected = list.SelectedItem as Row;
            Filter();
            MarkOrder();
            ShowRows(selected == null ? null : selected.Key);
            if (current.Shown.Count > 0)
                list.ScrollIntoView(current.Shown[0]);
        }

        /// <summary>The titles of the columns tell what the list is sorted by.</summary>
        private void MarkOrder()
        {
            // usually, devices are sorted by their name, and files by the reason why they don't fit
            bool files = current.Tab.FirstHeader == null;
            firstHeader.Visibility = files ? Visibility.Collapsed : Visibility.Visible;
            thirdHeader.IsEnabled = files;
            MarkHeader(files ? firstHeader : thirdHeader, false, null);
            MarkHeader(files ? thirdHeader : firstHeader, !settings.ByFile, files ? "Sort by reason" : "Sort by device name");
            MarkHeader(fileHeader, settings.ByFile, "Sort by file name");
        }

        private void MarkHeader(Button header, bool active, string hint)
        {
            header.Tag = !active ? "" : settings.Reversed ? "\uE70D" : "\uE70E";
            header.Foreground = Brush(active ? "Text" : "Muted");
            header.ToolTip = active ? "Turn the order around" : hint;
        }

        private void ShowRows(string rowKey)
        {
            List<Row> rows = current.Shown;
            filling = true;
            list.ItemsSource = rows;
            list.SelectedItem = rows.FirstOrDefault(row => row.Key == rowKey) ?? rows.FirstOrDefault();
            filling = false;
            if (list.SelectedItem != null)
                list.ScrollIntoView(list.SelectedItem);
            ShowDetail(list.SelectedItem as Row);

            copyButton.IsEnabled = rows.Count > 0;
            empty.Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            elsewhere.Children.Clear();
            if (rows.Count > 0)
                return;
            emptyNote.Text = "Nothing under \u201C" + current.Tab.Name + "\u201D matches your search.";
            foreach (TabView each in tabs.Where(tab => tab.Shown.Count > 0))
            {
                TabView view = each;
                Button link = new Button
                {
                    Content = Count(view.Shown.Count, "match", "matches") + " under \u201C" + view.Tab.Name + "\u201D",
                    Style = (Style)Window.FindResource("Link"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 6, 0, 0)
                };
                link.Click += delegate { view.Button.IsChecked = true; };
                elsewhere.Children.Add(link);
            }
        }

        /// <summary>Puts the keyboard on the selected row, so that the arrow keys work right away.</summary>
        private void FocusRow()
        {
            if (list.SelectedItem == null)
                return;
            list.UpdateLayout();
            ListBoxItem item = list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListBoxItem;
            if (item != null)
                item.Focus();
            else
                list.Focus();
        }

        private void OnDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // the scroll bar is part of the list too
            DependencyObject hit = e.OriginalSource as DependencyObject;
            if (e.ChangedButton == MouseButton.Left && hit != null && ItemsControl.ContainerFromElement(list, hit) != null)
                ShowSelected();
        }

        private void ShowSelected()
        {
            Row row = list.SelectedItem as Row;
            if (row != null)
                ShowInExplorer(row.Path);
        }

        private void CopySelected()
        {
            Row row = list.SelectedItem as Row;
            if (row != null)
                Copy(new[] { row });
        }

        private async void Copy(IEnumerable<Row> rows)
        {
            int mine = ++copies;
            try
            {
                Clipboard.SetDataObject(Rows.ToText(current.Tab, rows), true);
                copyButton.Content = "Copied";
            }
            catch (ExternalException)
            {
                copyButton.Content = "Clipboard is busy";
            }
            await Task.Delay(1500);
            if (mine == copies) // or a later copy is still being announced
                copyButton.Content = "Copy list";
        }

        // ---- the details beside it -----------------------------------------------------------

        private void ShowDetail(Row row)
        {
            if (row == detailed && row != null)
                return;
            detailed = row;
            detail.Children.Clear();
            detailScroll.ScrollToTop();
            if (row == null)
                return;

            DockPanel title = new DockPanel();
            Image icon = new Image
            {
                Source = Icons.For(row.Class, (int)Math.Round(TitleIcon * VisualTreeHelper.GetDpi(Window).DpiScaleX)),
                Width = TitleIcon,
                Height = TitleIcon,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            title.Children.Add(icon);
            if (row.Label != null)
            {
                ContentControl label = new ContentControl
                {
                    Content = row.Label,
                    Tag = row.LabelKind,
                    ToolTip = row.LabelHint,
                    Style = (Style)Window.FindResource("Pill"),
                    Margin = new Thickness(12, 0, 6, 0)
                };
                DockPanel.SetDock(label, Dock.Right);
                title.Children.Add(label);
            }
            title.Children.Add(new TextBlock
            {
                Text = row.Title,
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });
            detail.Children.Add(title);

            if (row.File != null)
                DescribeFile(row.File);
            else
                DescribeDevice(row);
            if (animate)
                detail.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        }

        private void DescribeDevice(Row row)
        {
            Fit best = row.Best;
            AddText(Explain(row), 14, "Text", 12);

            string id = best.Device.Id;
            AddHeading("Running now", "Properties", "Opens this device's own window, as in the Device Manager", () => ShowProperties(id));
            if (best.Running == null)
            {
                AddText(best.File.IsAddOn ? "This add-on isn't installed." : "No driver.", 14, "Text", 4);
            }
            else
            {
                AddText(Rows.Join(best.Running.Version, best.Running.DateText), 14, "Text", 4);
                AddText(InstalledName(best.Against), 12, "Muted", 2);
            }
            if (best.Device.Problem != 0)
                AddProblem(best.Device.Problem);

            AddHeading(row.Fits.Count == 1 ? "In this folder" : "In this folder, " + row.Fits.Count + " copies");
            foreach (Fit fit in row.Fits)
                AddCopy(fit);

            List<string> notes = row.Fits.Select(fit => fit.Release).Concat(new[] { best.Running })
                .Select(DateNote).Where(note => note != null).Distinct().ToList();
            if (notes.Count > 0)
                AddHeading(notes.Count == 1 ? "About the date" : "About the dates");
            foreach (string note in notes)
                AddText(note, 12, "Muted", 4);

            AddHeading("How it was recognised");
            AddCopyable(best.MatchedId, 13, 4);
            foreach (DeviceNames.Part part in DeviceNames.Explain(best.MatchedId))
                AddPair(part.Text, part.Meaning);
        }

        private static string Explain(Row row)
        {
            Fit best = row.Best;
            string text;
            switch (row.Standing)
            {
                case Standing.NoDriver:
                    text = "This device has no driver, and this folder has one that fits.";
                    break;
                case Standing.Newer:
                    text = "This folder has a newer version than the one you run.";
                    if (!best.File.IsAddOn)
                        text += " " + WhatWindowsWouldDo(best);
                    if (best.Release.CompareVersion(best.Running) < 0)
                        text += " Only its date is newer, its version number is lower.";
                    break;
                case Standing.Same:
                    return best.Identical ? "This folder has the exact file that is installed."
                                          : "This folder has the same version as the one you run.";
                case Standing.Older:
                    text = row.Fits.Count > 1
                        ? "You already run a newer version than every copy in this folder."
                        : "You already run a newer version than the copy in this folder.";
                    if (best.Release.CompareVersion(best.Running) > 0)
                        text += " Only its date is older, its version number is higher.";
                    break;
                default:
                    text = best.File.IsAddOn
                        ? "This add-on fits your device and isn't installed. An add-on changes settings of the main driver and doesn't replace it."
                        : "This is not the driver you run, but it fits too. " + WhatWindowsWouldDo(best);
                    break;
            }
            if (!best.File.IsAddOn && DeviceNames.IsGeneral(best.MatchedId))
                text += " It accepts every device of this kind, so it may not be meant for yours.";
            return text;
        }

        private static string WhatWindowsWouldDo(Fit fit)
        {
            if (fit.WindowsPrefersIt)
                return "If you installed it, Windows would switch to it.";
            if (fit.Unsigned)
                return "But it has no valid signature, so Windows would keep the one you have.";
            return "Even if you installed it, Windows would keep the one you have.";
        }

        /// <summary>Two dates that turn up again and again and look like mistakes, but are chosen on purpose.</summary>
        private static string DateNote(Release release)
        {
            if (release == null || release.Date == null)
                return null;
            if (release.Date == new DateTime(1968, 7, 18))
                return "Intel gives these files the date 18 Jul 1968, the day it was founded, so that they never replace a proper driver.";
            if (release.Date == new DateTime(2006, 6, 21))
                return "Microsoft gives the drivers that come with Windows the date 21 Jun 2006, so that a maker's own driver counts as newer.";
            return null;
        }

        private static string StandingWord(Standing standing)
        {
            switch (standing)
            {
                case Standing.Newer: return "newer";
                case Standing.Older: return "older";
                case Standing.Same: return "same";
                default: return "";
            }
        }

        private void AddProblem(uint code)
        {
            string meaning;
            switch (code)
            {
                case 1: meaning = "it isn't set up properly"; break;
                case 10: meaning = "it couldn't start"; break;
                case 14: meaning = "it needs a restart of the PC"; break;
                case 18: meaning = "its driver has to be installed again"; break;
                case 22: meaning = "it is switched off"; break;
                case 28: meaning = "it has no driver"; break;
                case 31: meaning = "its driver couldn't be loaded"; break;
                case 39: meaning = "its driver is damaged or missing"; break;
                case 43: meaning = "it reported a failure and was stopped"; break;
                case 52: meaning = "the signature of its driver isn't valid"; break;
                default: meaning = "it doesn't work properly"; break;
            }
            DockPanel line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            Border square = Square(Rows.SquareFor(Standing.NoDriver));
            square.VerticalAlignment = VerticalAlignment.Top;
            square.Margin = new Thickness(0, 5, 10, 0);
            line.Children.Add(square);
            line.Children.Add(new TextBlock
            {
                Text = "Windows reports a problem with this device: " + meaning + " (code " + code + ").",
                TextWrapping = TextWrapping.Wrap
            });
            detail.Children.Add(line);
        }

        private void AddCopy(Fit fit)
        {
            DockPanel line = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button show = Link("Show", "Opens its folder in the Explorer", () => ShowInExplorer(fit.File.Path));
            show.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(show, Dock.Right);
            line.Children.Add(show);
            Border square = Square(Rows.SquareFor(fit.Standing));
            square.Margin = new Thickness(0, 0, 10, 0);
            line.Children.Add(square);
            string word = StandingWord(fit.Standing);
            if (word.Length > 0)
            {
                TextBlock standing = new TextBlock { Text = word, FontSize = 12, Foreground = Brush("Muted"), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(standing, Dock.Right);
                line.Children.Add(standing);
            }
            line.Children.Add(new TextBlock
            {
                Text = Rows.Join(fit.Release.Version, fit.Release.DateText),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            detail.Children.Add(line);
            TextBox folder = AddCopyable(fit.File.Folder.Length == 0 ? fit.File.Name : fit.File.Folder, 12, 2);
            folder.Foreground = Brush("Muted");
            folder.Margin = new Thickness(20, 2, 0, 4);
        }

        private void DescribeFile(DriverFile file)
        {
            AddText(WhyNot(file) + AgainstInstalled(file), 14, "Text", 12);
            if (file.Refusal != Refusal.Unreadable)
            {
                AddHeading("Installed on this PC");
                AddText(file.Installed == null ? "No version of it" : Rows.Text(file.Installed.Release), 14, "Text", 4);
                if (file.Installed != null)
                    AddText(InstalledName(file.Installed), 12, "Muted", 2);
                AddHeading("In this folder");
                AddText(Rows.Text(file.Release), 14, "Text", 4);
            }
            if (file.Provider.Length > 0)
            {
                AddHeading("Made by");
                AddText(file.Provider, 14, "Text", 4);
            }
            if (file.FirstModel.Length > 0)
            {
                AddHeading("Made for");
                AddText(file.FirstModel + (file.ModelCount > 1 ? " and " + (file.ModelCount - 1) + " more" : ""), 14, "Text", 4);
            }
            AddHeading("Where it is", "Show", "Opens its folder in the Explorer", () => ShowInExplorer(file.Path));
            AddCopyable(file.Path, 13, 4);
        }

        private static string AgainstInstalled(DriverFile file)
        {
            if (file.Installed == null)
                return "";
            int version = file.Release.CompareVersion(file.Installed.Release);
            switch (file.AgainstInstalled)
            {
                case Standing.Newer:
                    return " It is newer than the copy installed on this PC."
                        + (version < 0 ? " Only its date is newer, its version number is lower." : "");
                case Standing.Older:
                    return " This PC has a newer copy installed."
                        + (version > 0 ? " Only the date here is older, the version number is higher." : "");
                case Standing.Same:
                    return " This PC has the same version installed.";
                default:
                    return " This PC has a copy installed, but one of the two doesn't say its version.";
            }
        }

        private static string InstalledName(InstalledFile file)
        {
            return file.OriginalName + (file.OriginalName.Equals(file.Name, StringComparison.OrdinalIgnoreCase) ? "" : ", installed as " + file.Name);
        }

        private static string WhyNot(DriverFile file)
        {
            switch (file.Refusal)
            {
                case Refusal.Unplugged:
                    return "It fits \u201C" + file.RefusalDetail + "\u201D. Windows remembers that device, but it isn't connected or active now.";
                case Refusal.Excluded:
                    return "It lists \u201C" + file.RefusalDetail + "\u201D, which is in this PC, but Windows wouldn't use this file for it.";
                case Refusal.NoSuchDevice:
                    return file.ModelCount == 1 ? "It is made for one device, and this PC doesn't have it."
                                                : "It is made for " + file.ModelCount + " devices, and this PC has none of them.";
                case Refusal.OtherWindows:
                    return "It has no devices listed for this version of Windows or this kind of processor.";
                case Refusal.NoDevices:
                    return "It lists no devices at all. Some files only install software or settings.";
                default:
                    return "Windows can't read this file. " + file.RefusalDetail + ".";
            }
        }

        // ---- building blocks for the details ---------------------------------------------------

        private void AddHeading(string text)
        {
            AddText(text, 12, "Muted", 22);
        }

        private void AddHeading(string text, string link, string hint, Action action)
        {
            DockPanel line = new DockPanel { Margin = new Thickness(0, 22, 0, 0) };
            Button button = Link(link, hint, action);
            DockPanel.SetDock(button, Dock.Right);
            line.Children.Add(button);
            line.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = Brush("Muted"), VerticalAlignment = VerticalAlignment.Center });
            detail.Children.Add(line);
        }

        private Button Link(string text, string hint, Action action)
        {
            Button button = new Button { Content = text, ToolTip = hint, Style = (Style)Window.FindResource("Link") };
            button.Click += delegate { action(); };
            return button;
        }

        private void AddText(string text, double size, string brush, double top)
        {
            detail.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = Brush(brush),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, top, 0, 0)
            });
        }

        private TextBox AddCopyable(string text, double size, double top)
        {
            TextBox box = new TextBox
            {
                Text = text,
                FontSize = size,
                Style = (Style)Window.FindResource("Copyable"),
                Margin = new Thickness(0, top, 0, 0)
            };
            detail.Children.Add(box);
            return box;
        }

        private void AddPair(string name, string meaning)
        {
            Grid grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            TextBlock left = new TextBlock { Text = name, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0) };
            TextBlock right = new TextBlock { Text = meaning, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("Muted") };
            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            detail.Children.Add(grid);
        }

        // ---- choosing a folder, keyboard ----------------------------------------------------------

        private void ChooseFolder()
        {
            string chosen = FolderPicker.Show(new WindowInteropHelper(Window).Handle, folderBox.Text.Trim());
            if (chosen == null)
                return;
            folderBox.Text = chosen;
            Check();
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            bool lists = results.IsVisible && !Busy;

            if (e.Key == Key.F5)
                Check();
            else if (e.Key == Key.Enter && folderBox.IsKeyboardFocused)
                Check();
            else if (control && e.Key == Key.O && !Busy)
                ChooseFolder();
            else if (control && e.Key == Key.F && lists)
                searchBox.Focus();
            else if (control && e.Key == Key.Tab && lists)
                NextTab(shift ? -1 : 1);
            else if (e.Key == Key.Escape && Busy)
                stop.Cancel();
            else if (e.Key == Key.Escape && lists && searchBox.Text.Length > 0)
                searchBox.Text = "";
            else if ((e.Key == Key.Down || e.Key == Key.Enter) && lists && searchBox.IsKeyboardFocused)
                FocusRow();
            else if (e.Key == Key.Enter && lists && list.IsKeyboardFocusWithin)
                ShowSelected();
            else if (control && e.Key == Key.C && lists && list.IsKeyboardFocusWithin)
                CopySelected();
            else
                return;
            e.Handled = true;
        }

        private static string DroppedFolder(DragEventArgs e)
        {
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0)
                return null;
            return Directory.Exists(paths[0]) ? paths[0] : Path.GetDirectoryName(paths[0]);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            string folder = Busy ? null : DroppedFolder(e);
            e.Effects = folder != null ? DragDropEffects.Copy : DragDropEffects.None;
            dropPath.Text = folder ?? "";
            dropArea.Visibility = folder != null ? Visibility.Visible : Visibility.Collapsed;
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            dropArea.Visibility = Visibility.Collapsed;
            e.Handled = true;
            string folder = Busy ? null : DroppedFolder(e);
            if (folder == null)
                return;
            folderBox.Text = folder;
            Window.Activate();
            Check();
        }

        // ---- the window itself ----------------------------------------------------------------------

        private void PlaceWindow()
        {
            Rect area = SystemParameters.WorkArea;
            Window.Width = Math.Min(Window.Width, area.Width);
            Window.Height = Math.Min(Window.Height, area.Height);
            if (!settings.Window.IsEmpty)
            {
                Window.WindowStartupLocation = WindowStartupLocation.Manual;
                Window.Left = settings.Window.X;
                Window.Top = settings.Window.Y;
                Window.Width = settings.Window.Width;
                Window.Height = settings.Window.Height;
            }
            if (settings.Maximized)
                Window.WindowState = WindowState.Maximized;
        }

        private void RememberPlace()
        {
            settings.Window = Window.RestoreBounds;
            settings.Maximized = Window.WindowState == WindowState.Maximized;
            settings.Save();
        }

        private bool IsNarrow
        {
            get { return Window.ActualWidth < NarrowWidth; }
        }

        private double TabGap
        {
            get { return IsNarrow ? 15 : 24; }
        }

        /// <summary>In a narrow window the details go below the list, and everything moves closer together.</summary>
        private void Reflow()
        {
            bool narrow = IsNarrow;
            sideColumn.MinWidth = waitingSide.MinWidth = narrow ? 0 : 400;
            sideColumn.Width = waitingSide.Width = new GridLength(narrow ? 0 : 3, GridUnitType.Star);
            belowRow.Height = new GridLength(narrow ? 2 : 0, GridUnitType.Star);
            Grid.SetColumn(detailCard, narrow ? 0 : 1);
            Grid.SetRow(detailCard, narrow ? 1 : 0);
            detailCard.Margin = narrow ? new Thickness(0, 12, 0, 0) : new Thickness(12, 0, 0, 0);
            headline.FontSize = narrow ? 20 : 24;
            foreach (TabView view in tabs)
                view.Button.Margin = new Thickness(0, 0, TabGap, 0);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private void PrepareFrame()
        {
            const int DarkMode = 20, CaptionColor = 35;
            SetFrame(DarkMode, 1);
            SetFrame(CaptionColor, 0x1E1C1C); // the window's own background, as BGR
            Reveal();
        }

        /// <summary>Keeps the window out of sight until it is painted, or it would flash white for a moment.</summary>
        private async void Reveal()
        {
            const int Hidden = 13;
            SetFrame(Hidden, 1);
            Window.ContentRendered += delegate { SetFrame(Hidden, 0); };
            await Task.Delay(1000); // in case Windows never asks for it to be painted
            SetFrame(Hidden, 0);
        }

        private void SetFrame(int attribute, int value)
        {
            IntPtr handle = new WindowInteropHelper(Window).Handle;
            if (handle != IntPtr.Zero)
                DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
        }

        // ---- helpers --------------------------------------------------------------------------------

        private T Find<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        private Brush Brush(string name)
        {
            return (Brush)Window.FindResource(name);
        }

        private void Fade(UIElement element, double to, int milliseconds)
        {
            element.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(to, TimeSpan.FromMilliseconds(animate ? milliseconds : 0)));
        }

        /// <summary>Text that is cut off shows in full when the mouse rests on it.</summary>
        private static void OfferWholeText(object sender, MouseEventArgs e)
        {
            TextBlock block = (TextBlock)sender;
            if (block.TextTrimming == TextTrimming.None)
                return;
            FormattedText whole = new FormattedText(block.Text, CultureInfo.CurrentCulture, block.FlowDirection,
                new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch), block.FontSize,
                block.Foreground, VisualTreeHelper.GetDpi(block).PixelsPerDip);
            block.ToolTip = whole.Width > block.ActualWidth + 1 ? block.Text : null;
        }

        private static Border Square(Brush brush)
        {
            return new Border
            {
                Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = brush,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static string Count(int count, string one, string many = null)
        {
            return count + " " + (count == 1 ? one : many ?? one + "s");
        }

        private static void ShowInExplorer(string path)
        {
            // for a file that is gone, Explorer would open some other folder
            string folder = Path.GetDirectoryName(path);
            if (File.Exists(path))
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            else if (Directory.Exists(folder))
                Process.Start("explorer.exe", "\"" + folder + "\"");
        }

        private static void ShowProperties(string deviceId)
        {
            Process.Start("rundll32.exe", "devmgr.dll,DeviceProperties_RunDLL /DeviceID \"" + deviceId + "\"");
        }

        private static ImageSource LoadIcon()
        {
            Stream icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("DriverFit.ico");
            return icon == null ? null : System.Windows.Media.Imaging.BitmapFrame.Create(icon);
        }
    }
}
