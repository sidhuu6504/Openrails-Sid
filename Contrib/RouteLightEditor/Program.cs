using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ORTS.Settings;

namespace Orts.RouteLightEditor
{
    static class Program
    {
        static readonly string Preferences = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RouteLightEditor", "MstsFolder.txt");

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 1 || args.Length == 2 && args[1] == "--night")
            {
                Orts.RouteLightEditorHost.Open(Path.GetFullPath(args[0]), args.Length == 2);
                return;
            }

            using var picker = new Form
            {
                Text = "Route Light Editor", Width = 580, Height = 440,
                StartPosition = FormStartPosition.CenterScreen, MinimumSize = new System.Drawing.Size(450, 320),
                MaximizeBox = false, AutoScaleMode = AutoScaleMode.Font,
            };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 4 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            picker.Controls.Add(layout);

            var rootLabel = new Label { Text = "MSTS installation folder", AutoSize = true };
            layout.Controls.Add(rootLabel, 0, 0);
            layout.SetColumnSpan(rootLabel, 2);
            var rootBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
            var browse = new Button { Text = "Change folder…", AutoSize = true };
            layout.Controls.Add(rootBox, 0, 1);
            layout.Controls.Add(browse, 1, 1);
            var routes = new ListBox { Dock = DockStyle.Fill };
            routes.AccessibleName = "Installed routes";
            layout.Controls.Add(routes, 0, 2);
            layout.SetColumnSpan(routes, 2);
            var status = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
            var open = new Button { Text = "Open 3D route", AutoSize = true, Enabled = false };
            layout.Controls.Add(status, 0, 3);
            layout.Controls.Add(open, 1, 3);
            picker.AcceptButton = open;

            string[] listed = Array.Empty<string>();
            void RefreshRoutes()
            {
                string[] available = Array.Empty<string>();
                try
                {
                    if (IsInstallation(rootBox.Text))
                        available = Directory.EnumerateDirectories(Path.Combine(rootBox.Text, "ROUTES"))
                            .Where(path => Directory.EnumerateFiles(path, "*.trk").Any())
                            .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToArray();
                    status.Text = string.IsNullOrEmpty(rootBox.Text) ? "Choose the folder containing ROUTES." :
                        available.Length == 0 ? "No routes found." : $"{available.Length} routes";
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    status.Text = "The ROUTES folder could not be read.";
                }

                if (available.SequenceEqual(listed, StringComparer.OrdinalIgnoreCase)) return;
                var selected = (routes.SelectedItem as RouteChoice)?.Path;
                listed = available;
                var choices = available.Select(path => new RouteChoice(path)).ToArray();
                routes.DataSource = choices;
                var previous = choices.FirstOrDefault(choice => string.Equals(choice.Path, selected, StringComparison.OrdinalIgnoreCase));
                if (previous != null) routes.SelectedItem = previous;
                open.Enabled = routes.SelectedItem != null;
            }

            void OpenRoute()
            {
                if (routes.SelectedItem is RouteChoice choice && Directory.Exists(choice.Path))
                    picker.DialogResult = DialogResult.OK;
                else RefreshRoutes();
            }

            browse.Click += (_, _) =>
            {
                using var folders = new FolderBrowserDialog { Description = "Choose the MSTS folder containing ROUTES", UseDescriptionForTitle = true };
                if (IsInstallation(rootBox.Text)) folders.SelectedPath = rootBox.Text;
                if (folders.ShowDialog(picker) != DialogResult.OK) return;
                string path = folders.SelectedPath;
                if (!IsInstallation(path) && string.Equals(Path.GetFileName(path), "ROUTES", StringComparison.OrdinalIgnoreCase))
                    path = Path.GetDirectoryName(path);
                if (!IsInstallation(path))
                {
                    MessageBox.Show(picker, "Choose the installation folder containing ROUTES.", "MSTS folder",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                rootBox.Text = path;
                SaveFolder(path);
                RefreshRoutes();
            };
            routes.SelectedIndexChanged += (_, _) => open.Enabled = routes.SelectedItem != null;
            routes.DoubleClick += (_, _) => OpenRoute();
            open.Click += (_, _) => OpenRoute();
            using var refresh = new Timer { Interval = 3000 };
            refresh.Tick += (_, _) => RefreshRoutes();
            rootBox.Text = FindFolder();
            RefreshRoutes();
            refresh.Start();
            if (picker.ShowDialog() != DialogResult.OK) return;
            refresh.Stop();
            SaveFolder(rootBox.Text);
            Orts.RouteLightEditorHost.Open(((RouteChoice)routes.SelectedItem).Path, false);
        }

        static bool IsInstallation(string path) => !string.IsNullOrWhiteSpace(path) && Directory.Exists(Path.Combine(path, "ROUTES"));

        static string FindFolder()
        {
            try
            {
                if (File.Exists(Preferences))
                {
                    string saved = File.ReadAllText(Preferences).Trim();
                    if (IsInstallation(saved)) return saved;
                }
                var settings = new UserSettings(Array.Empty<string>());
                return settings.Folders.Folders.Values.FirstOrDefault(IsInstallation) ??
                    (IsInstallation(@"C:\MSTS OR") ? @"C:\MSTS OR" : "");
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return ""; }
        }

        static void SaveFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Preferences));
                File.WriteAllText(Preferences, path);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                MessageBox.Show("This folder can be used now, but the preference could not be saved.", "MSTS folder",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        sealed class RouteChoice
        {
            public string Path { get; }
            public RouteChoice(string path) => Path = path;
            public override string ToString() => System.IO.Path.GetFileName(Path);
        }
    }
}
