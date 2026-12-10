using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Orts.Formats.Msts;
using Orts.Simulation;
using Orts.Simulation.Physics;
using RollingStockLoader = Orts.Simulation.RollingStocks.RollingStock;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ORTS.Common;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace Orts.Viewer3D
{
    [Flags]
    internal enum RouteEditorMotion
    {
        None = 0, Forward = 1, Back = 2, Left = 4, Right = 8, Up = 16, Down = 32, Fast = 64,
    }

    internal sealed class RouteEditorCamera : FreeRoamCamera
    {
        public RouteEditorCamera(Viewer viewer) : base(viewer, null)
        {
        }

        public void Jump(WorldLocation position, float heading)
        {
            position.Location.Y += 14;
            position.Normalize();
            SetLocation(position);
            RotationXRadians = 0.35f;
            RotationYRadians = heading;
            Activate();
        }

        public void Fly(ElapsedTime elapsedTime, RouteEditorMotion motion)
        {
            var keys = Keyboard.GetState();
            float speed = elapsedTime.RealSeconds *
                (keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift) ||
                    (motion & RouteEditorMotion.Fast) != 0 ? 120 : 14);
            int Down(Keys key, RouteEditorMotion button) => keys.IsKeyDown(key) || (motion & button) != 0 ? 1 : 0;

            if (UserInput.IsMouseRightButtonDown)
            {
                RotateDown(GetMouseDelta(UserInput.MouseMoveY));
                RotateRight(GetMouseDelta(UserInput.MouseMoveX));
            }
            float pitch = MathF.Cos(RotationXRadians);
            var forward = new Vector3(MathF.Sin(RotationYRadians) * pitch,
                -MathF.Sin(RotationXRadians), MathF.Cos(RotationYRadians) * pitch);
            var right = new Vector3(MathF.Cos(RotationYRadians), 0, -MathF.Sin(RotationYRadians));
            var movement = right * (Down(Keys.D, RouteEditorMotion.Right) - Down(Keys.A, RouteEditorMotion.Left)) +
                forward * (Down(Keys.W, RouteEditorMotion.Forward) - Down(Keys.S, RouteEditorMotion.Back)) +
                Vector3.Up * (Down(Keys.E, RouteEditorMotion.Up) - Down(Keys.Q, RouteEditorMotion.Down));
            if (movement != Vector3.Zero)
            {
                var position = CameraWorldLocation;
                position.Location += Vector3.Normalize(movement) * speed;
                position.Normalize();
                SetLocation(position);
            }
        }
    }

    internal sealed class RouteLightPreview : IDisposable
    {
        readonly Viewer viewer;
        readonly string route;
        readonly RouteLightFile file;
        readonly RouteLightViewport lightViewport;
        readonly RouteEditorCamera camera;
        readonly PlatformItem[] stations;
        FlowLayoutPanel toolbar;
        TrackBar timeSlider;
        ComboBox stationList;
        RouteLightInspector inspector;
        bool dirty;
        bool appearanceDirty;
        int pendingWeather = -1;
        ComboBox weatherPicker;
        ComboBox placementMode;
        NumericUpDown placementCount;
        Form settingsWindow;
        Train previewTrain;
        Button previewPlaybackButton;
        string previewConsistPath;
        volatile bool previewPlaying;
        volatile bool previewPlaced;
        volatile bool removePreview;
        sealed record ConsistPlacement(string Consist, WorldLocation Hit, bool Reverse);
        ConsistPlacement pendingConsist;
        readonly CheckBox previewReverse = new CheckBox { Text = "Reverse", AutoSize = true, Margin = new Padding(4, 6, 3, 3) };
        internal bool HasRain => viewer.Simulator.WeatherType == WeatherType.Rain;
        internal bool HasPrecipitation => viewer.Simulator.WeatherType != WeatherType.Clear;
        bool previewPending;
        bool confirmClose;
        int pendingStation = -1;
        int pendingTime = -1;
        readonly Queue<(Point Point, bool Down, bool Toggle, bool Add)> pointerEvents = new Queue<(Point, bool, bool, bool)>();
        int heldMotion;
        int pressedMotion;
        volatile bool cameraInputBlocked;
        ComboBox axisSpace;
        Button copyButton, pasteButton, undoButton, redoButton;
        EditorShortcuts editorShortcuts;
        bool pendingPaste;
        Point? lastScenePoint;
        bool nightKeyHeld;
        bool escapeHeld;

        public RouteLightPreview(Viewer viewer)
        {
            this.viewer = viewer;
            route = viewer.Simulator.RoutePath;
            camera = new RouteEditorCamera(viewer);
            stations = viewer.Simulator.TDB.TrackDB.TrItemTable.OfType<PlatformItem>()
                .Where(platform => !string.IsNullOrWhiteSpace(platform.Station) && float.IsFinite(platform.X) &&
                    float.IsFinite(platform.Y) && float.IsFinite(platform.Z))
                .GroupBy(platform => platform.Station.Trim(), StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(group => group.First())
                .ToArray();
            file = PlatformRouteLights.Load(viewer.Simulator);
            viewer.MaterialManager.ReloadRouteLights(file);
            lightViewport = new RouteLightViewport(file, viewer.GraphicsDevice, MarkDraftChanged, () => previewPending = true);
        }

        int initialStation = -1;

        public void ActivateCamera()
        {
            initialStation = Array.FindIndex(stations, item =>
                item.Station.Contains("Shoranur", StringComparison.OrdinalIgnoreCase) ||
                item.Station.Contains("Shornur", StringComparison.OrdinalIgnoreCase) ||
                item.Station.Contains("Shoranore", StringComparison.OrdinalIgnoreCase));
            if (initialStation < 0 && stations.Length > 0) initialStation = 0;
            if (initialStation >= 0) JumpToStation(initialStation);
            else
            {
                var start = viewer.Simulator.TRK.Tr_RouteFile.RouteStart;
                var position = new WorldLocation((int)start.WX, (int)start.WZ, (float)start.X, 0, (float)start.Z);
                position.Location.Y = viewer.Tiles.LoadAndGetElevation(position.TileX, position.TileZ,
                    position.Location.X, position.Location.Z, false);
                camera.Jump(position, 0);
            }
            System.Diagnostics.Trace.TraceInformation(
                "Route editor ready: shadows={0}, anti-aliasing={1}, view distance={2} m, stations={3}.",
                viewer.Settings.DynamicShadows, viewer.Settings.AntiAliasing, viewer.Settings.ViewingDistance, stations.Length);
        }

        void JumpToStation(int index)
        {
            var platform = stations[index];
            var location = new WorldLocation(platform.TileX, platform.TileZ, platform.X, platform.Y, platform.Z);
            var heading = 0f;
            var links = viewer.Simulator.TDB.TrackDB.TrItemTable;
            if (platform.LinkedPlatformItemId < links.Length && links[platform.LinkedPlatformItemId] is PlatformItem other)
            {
                var otherLocation = new WorldLocation(other.TileX, other.TileZ, other.X, other.Y, other.Z);
                var delta = WorldLocation.GetDistance2D(location, otherLocation);
                heading = MathF.Atan2(delta.X, delta.Y);
            }
            camera.Jump(location, heading);
            System.Diagnostics.Trace.TraceInformation("Route editor camera: {0}.", platform.Station.Trim());
        }

        public void CreateToolbar()
        {
            var owner = Control.FromHandle(viewer.Game.Window.Handle) as Form;
            if (owner == null) return;
            owner.Text = $"{viewer.Simulator.RouteName} — Route Light Editor";
            AttachViewportInput(owner);
            toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, WrapContents = true,
                Padding = new Padding(7, 4, 7, 4), BackColor = System.Drawing.SystemColors.Control,
            };
            stationList = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = 235,
                AutoCompleteSource = AutoCompleteSource.ListItems, AutoCompleteMode = AutoCompleteMode.SuggestAppend,
                AccessibleName = "Station",
            };
            stationList.Items.AddRange(stations.Select(item => (object)item.Station.Trim()).ToArray());
            stationList.SelectedIndex = initialStation;
            var jump = new Button { Text = "Jump", AutoSize = true, Enabled = initialStation >= 0 };
            void RequestJump()
            {
                if (stationList.SelectedIndex >= 0)
                    Interlocked.Exchange(ref pendingStation, stationList.SelectedIndex);
                ReturnToViewport();
            }
            jump.Click += (_, _) => RequestJump();
            stationList.KeyDown += (_, args) =>
            {
                if (args.KeyCode == System.Windows.Forms.Keys.Enter)
                {
                    RequestJump();
                    args.SuppressKeyPress = true;
                }
            };
            timeSlider = new TrackBar
            {
                Minimum = 0, Maximum = 1439, TickStyle = TickStyle.None, Width = 275,
                SmallChange = 5, LargeChange = 60, AutoSize = false, Height = 28,
                Value = (int)viewer.Simulator.ClockTime / 60, AccessibleName = "Time of day",
            };
            timeSlider.MouseUp += (_, _) => ReturnToViewport();
            var time = new Label { Text = TimeSpan.FromMinutes(timeSlider.Value).ToString(@"hh\:mm"), AutoSize = true, Margin = new Padding(3, 7, 10, 3) };
            timeSlider.ValueChanged += (_, _) =>
            {
                time.Text = TimeSpan.FromMinutes(timeSlider.Value).ToString(@"hh\:mm");
                Interlocked.Exchange(ref pendingTime, timeSlider.Value);
            };
            var weather = new MenuStrip { Dock = DockStyle.None, AutoSize = true, AccessibleName = "Editor menus" };
            var window = new ToolStripMenuItem("Window");
            var editWeather = new ToolStripMenuItem("Edit rainy-season surfaces") { Enabled = HasRain };
            editWeather.Click += (_, _) => EditWeather();
            window.DropDownItems.Add(editWeather);
            window.DropDownItems.Add("Edit main signals", null, (_, _) => EditSignal(false));
            window.DropDownItems.Add("Edit white signals", null, (_, _) => EditSignal(true));
            weather.Items.Add(window);
            toolbar.Controls.Add(weather);
            weatherPicker = new ComboBox { Width = 125, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Weather" };
            weatherPicker.Items.AddRange(new object[] { "Clear", "Rain / Monsoon", "Snow" });
            weatherPicker.SelectedIndex = HasRain ? 1 : viewer.Simulator.WeatherType == WeatherType.Snow ? 2 : 0;
            weatherPicker.SelectedIndexChanged += (_, _) =>
            {
                Interlocked.Exchange(ref pendingWeather, weatherPicker.SelectedIndex);
                editWeather.Enabled = weatherPicker.SelectedIndex == 1;
            };
            weatherPicker.DropDownClosed += (_, _) => ReturnToViewport();
            toolbar.Controls.Add(new Label { Text = "Weather", AutoSize = true, Margin = new Padding(4, 7, 2, 3) });
            toolbar.Controls.Add(weatherPicker);
            toolbar.Controls.Add(new Label { Text = "Station", AutoSize = true, Margin = new Padding(3, 7, 6, 3) });
            toolbar.Controls.Add(stationList);
            toolbar.Controls.Add(jump);
            toolbar.Controls.Add(new Label { Text = "Time", AutoSize = true, Margin = new Padding(12, 7, 5, 3) });
            toolbar.Controls.Add(timeSlider);
            toolbar.Controls.Add(time);
            axisSpace = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, AccessibleName = "Move axes" };
            axisSpace.Items.AddRange(new object[] { "1  View", "2  World" });
            axisSpace.SelectedIndex = 1;
            lightViewport.ViewAxes = false;
            axisSpace.SelectedIndexChanged += (_, _) => lightViewport.ViewAxes = axisSpace.SelectedIndex == 0;
            axisSpace.DropDownClosed += (_, _) => ReturnToViewport();
            toolbar.Controls.Add(axisSpace);
            var rotate = new CheckBox { Appearance = Appearance.Button, Text = "Rotate", AutoSize = true };
            rotate.CheckedChanged += (_, _) =>
            {
                lightViewport.RotateMode = rotate.Checked;
                rotate.Text = rotate.Checked ? "Move" : "Rotate";
                ReturnToViewport();
            };
            toolbar.Controls.Add(rotate);
            placementMode = new ComboBox { Width = 115, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Placement mode" };
            placementMode.Items.AddRange(new object[] { "Place one", "Along track", "Along road", "Signal lens", "Place consist" });
            placementMode.SelectedIndex = 0;
            placementMode.DropDownClosed += (_, _) => ReturnToViewport();
            toolbar.Controls.Add(placementMode);
            placementCount = new NumericUpDown { Minimum = 1, Maximum = 100, Value = 5, Width = 54, AccessibleName = "Number of lights" };
            toolbar.Controls.Add(placementCount);
            Button AddEditButton(string label, Action command)
            {
                var button = new Button { Text = label, AutoSize = true };
                button.Click += (_, _) =>
                {
                    command();
                    ReturnToViewport();
                };
                toolbar.Controls.Add(button);
                return button;
            }

            AddEditButton("Load consist…", ChooseConsist);
            toolbar.Controls.Add(previewReverse);
            previewPlaybackButton = AddEditButton("Play preview", () => previewPlaying = !previewPlaying);
            previewPlaybackButton.Enabled = false;
            AddEditButton("Remove consist", () => removePreview = true);
            copyButton = AddEditButton("Copy", CopyLights);
            pasteButton = AddEditButton("Paste", () => pendingPaste = true);
            undoButton = AddEditButton("Undo", lightViewport.Undo);
            redoButton = AddEditButton("Redo", lightViewport.Redo);
            AddEditButton("Full screen", viewer.RenderProcess.ToggleFullScreen);
            editorShortcuts = new EditorShortcuts(owner, FindShortcut);
            Application.AddMessageFilter(editorShortcuts);
            inspector = new RouteLightInspector(lightViewport, SaveChanges);
            owner.Controls.Add(inspector);
            owner.FormClosing += (_, args) =>
            {
                if (!dirty || confirmClose || args.CloseReason != CloseReason.UserClosing) return;
                args.Cancel = true;
                confirmClose = true;
                inspector.SetStatus(true, "Save changes, or close again to discard.");
            };
            owner.Controls.Add(toolbar);
            toolbar.BringToFront();
            ReturnToViewport();
        }

        void AttachViewportInput(Form owner)
        {
            owner.KeyPreview = true;
            owner.KeyDown += (_, args) =>
            {
                if (stationList?.DroppedDown == true || axisSpace?.DroppedDown == true || inspector?.ContainsFocus == true) return;
                if (axisSpace != null && !args.Control && !args.Alt)
                {
                    if (args.KeyCode == System.Windows.Forms.Keys.D1) axisSpace.SelectedIndex = 1;
            lightViewport.ViewAxes = false;
                    if (args.KeyCode == System.Windows.Forms.Keys.D2) axisSpace.SelectedIndex = 1;
                }
                var motion = MotionForKey(args.KeyCode);
                if (motion == RouteEditorMotion.None) return;
                Interlocked.Or(ref heldMotion, (int)motion);
                Interlocked.Or(ref pressedMotion, (int)(motion | (args.Shift ? RouteEditorMotion.Fast : RouteEditorMotion.None)));
                args.Handled = true;
            };
            owner.KeyUp += (_, args) => Interlocked.And(ref heldMotion, ~(int)MotionForKey(args.KeyCode));
            owner.Deactivate += (_, _) =>
            {
                Interlocked.Exchange(ref heldMotion, 0);
                Interlocked.Exchange(ref pressedMotion, 0);
                pointerEvents.Clear();
            };
            owner.MouseDown += (_, args) =>
            {
                if (args.Button != MouseButtons.Left) return;
                var modifiers = Control.ModifierKeys;
                pointerEvents.Enqueue((new Point(args.X, args.Y), true,
                    (modifiers & System.Windows.Forms.Keys.Control) != 0,
                    (modifiers & System.Windows.Forms.Keys.Shift) != 0));
                owner.Capture = true;
            };
            owner.MouseUp += (_, args) =>
            {
                if (args.Button != MouseButtons.Left) return;
                pointerEvents.Enqueue((new Point(args.X, args.Y), false, false, false));
                owner.Capture = false;
            };
        }

        void CopyLights()
        {
            int count = lightViewport.Copy();
            if (count > 0) inspector.SetStatus(dirty, count == 1 ? "Copied 1 light" : $"Copied {count} lights");
        }

        Action FindShortcut(System.Windows.Forms.Keys key, System.Windows.Forms.Keys modifiers)
        {
            if (key == System.Windows.Forms.Keys.F11 || key == System.Windows.Forms.Keys.Enter &&
                (modifiers & System.Windows.Forms.Keys.Alt) != 0)
                return viewer.RenderProcess.ToggleFullScreen;
            if (key == System.Windows.Forms.Keys.P && (modifiers & System.Windows.Forms.Keys.Alt) != 0 && weatherPicker != null)
                return () => weatherPicker.SelectedIndex = (weatherPicker.SelectedIndex + 1) % weatherPicker.Items.Count;

            if ((modifiers & System.Windows.Forms.Keys.Control) == 0 || (modifiers & System.Windows.Forms.Keys.Alt) != 0 ||
                stationList?.DroppedDown == true || axisSpace?.DroppedDown == true) return null;
            // Keep native text copy/paste in the inspector, particularly for hex codes.
            return key switch
            {
                System.Windows.Forms.Keys.C when inspector?.ContainsFocus != true => CopyLights,
                System.Windows.Forms.Keys.V when inspector?.ContainsFocus != true => () => pendingPaste = true,
                System.Windows.Forms.Keys.Z => lightViewport.Undo,
                System.Windows.Forms.Keys.Y => lightViewport.Redo,
                _ => null,
            };
        }

        sealed class EditorShortcuts : IMessageFilter
        {
            readonly Form owner;
            readonly Func<System.Windows.Forms.Keys, System.Windows.Forms.Keys, Action> find;

            public EditorShortcuts(Form owner, Func<System.Windows.Forms.Keys, System.Windows.Forms.Keys, Action> find)
            {
                this.owner = owner;
                this.find = find;
            }

            public bool PreFilterMessage(ref Message message)
            {
                const int KeyDown = 0x100, SystemKeyDown = 0x104;
                if (Form.ActiveForm != owner || (message.Msg != KeyDown && message.Msg != SystemKeyDown)) return false;
                var key = (System.Windows.Forms.Keys)message.WParam.ToInt32();
                var modifiers = Control.ModifierKeys;
                if ((message.LParam.ToInt64() & (1L << 29)) != 0) modifiers |= System.Windows.Forms.Keys.Alt;
                var command = find(key, modifiers);
                if (command == null) return false;
                if ((message.LParam.ToInt64() & (1L << 30)) == 0) command();
                return true;
            }
        }
        static RouteEditorMotion MotionForKey(System.Windows.Forms.Keys key) => key switch
        {
            System.Windows.Forms.Keys.W => RouteEditorMotion.Forward,
            System.Windows.Forms.Keys.S => RouteEditorMotion.Back,
            System.Windows.Forms.Keys.A => RouteEditorMotion.Left,
            System.Windows.Forms.Keys.D => RouteEditorMotion.Right,
            System.Windows.Forms.Keys.E => RouteEditorMotion.Up,
            System.Windows.Forms.Keys.Q => RouteEditorMotion.Down,
            _ => RouteEditorMotion.None,
        };

        void ReturnToViewport()
        {
            if (Control.FromHandle(viewer.Game.Window.Handle) is Form owner)
            {
                owner.ActiveControl = null;
                owner.Focus();
            }
        }

        void MarkDraftChanged()
        {
            dirty = lightViewport.IsDirty || appearanceDirty;
            previewPending = true;
            confirmClose = false;
            inspector?.SetStatus(dirty);
        }

        void SaveChanges()
        {
            try { file.Save(route); }
            catch (Exception error) when (error is InvalidDataException || error is IOException ||
                error is UnauthorizedAccessException || error is InvalidOperationException)
            {
                inspector.SetStatus(true, error.Message);
                return;
            }
            lightViewport.MarkSaved();
            appearanceDirty = false;
            dirty = false;
            confirmClose = false;
            inspector.SetStatus(false, "Saved");
            ReturnToViewport();
        }

        public void Update(ElapsedTime elapsed)
        {
            if (removePreview)
            {
                removePreview = false;
                RemovePreviewTrain();
            }

            if (Interlocked.Exchange(ref pendingConsist, null) is { } request)
            {
                PlacePreviewTrain(request.Consist, request.Hit, request.Reverse);
            }

            if (previewPlaying && previewTrain != null)
            {
                const float speed = 20f / 3.6f;
                float elapsedSeconds = Math.Clamp(elapsed.RealSeconds, 0f, 0.15f);
                float distance = speed * elapsedSeconds;
                var front = new Traveller(previewTrain.FrontTDBTraveller);
                float remainder = front.Move(distance);
                previewTrain.SpeedMpS = speed;
                previewTrain.CalculatePositionOfCars(elapsedSeconds, distance - remainder);
                if (remainder > 0.001f) previewPlaying = false;
            }
            else if (previewTrain != null)
                previewTrain.SpeedMpS = 0;

            int weather = Interlocked.Exchange(ref pendingWeather, -1);
            if (weather >= 0)
            {
                viewer.Simulator.WeatherType = weather == 1 ? WeatherType.Rain : weather == 2 ? WeatherType.Snow : WeatherType.Clear;
                viewer.Simulator.Weather.PrecipitationLiquidity = weather == 2 ? 0f : 1f;
                viewer.Simulator.Weather.PrecipitationIntensityPPSPM2 = weather == 1 ? 0.045f : weather == 2 ? 0.005f : 0f;
                viewer.Simulator.Weather.CloudCoverFactor = weather == 1 ? 0.72f : weather == 2 ? 0.60f : 0.05f;
                viewer.Simulator.Weather.VisibilityM = weather == 1 ? 1100f : weather == 2 ? 500f : 20000f;
            }
            int station = Interlocked.Exchange(ref pendingStation, -1);
            if (station >= 0) JumpToStation(station);
            int minutes = Interlocked.Exchange(ref pendingTime, -1);
            if (minutes >= 0) viewer.Simulator.ClockTime = minutes * 60;
            int motions = Volatile.Read(ref heldMotion) | Interlocked.Exchange(ref pressedMotion, 0);
            if (viewer.Game.IsActive && !cameraInputBlocked)
                camera.Fly(elapsed, (RouteEditorMotion)motions);
            viewer.RenderProcess.IsMouseVisible = true;
        }

        public void Draw(RenderFrame frame, GraphicsDevice graphicsDevice, Viewport viewport,
            Matrix view, Matrix projection, Vector3 eye, Point cameraTile)
        {
            var mouse = Mouse.GetState();
            var pointer = new Point(mouse.X, mouse.Y);
            var keys = Keyboard.GetState();
            bool active = viewer.Game.IsActive;
            int top = Math.Max(viewport.Y, toolbar?.Bottom ?? 0);
            int right = Math.Min(viewport.Bounds.Right, inspector?.Left ?? viewport.Bounds.Right);
            if (right <= viewport.X || top >= viewport.Bounds.Bottom) return;
            var canvas = new Rectangle(viewport.X, top, right - viewport.X, viewport.Bounds.Bottom - top);
            if (active && canvas.Contains(pointer)) lastScenePoint = pointer;
            if (pendingPaste)
            {
                pendingPaste = false;
                if (lightViewport.CanPaste)
                {
                    WorldLocation? destination = null;
                    if (lastScenePoint is Point at && canvas.Contains(at) &&
                        frame.TryPickRouteSurface(graphicsDevice, viewport, at, out var hit))
                        destination = new WorldLocation(cameraTile.X, cameraTile.Y, hit.X, hit.Y + 5, -hit.Z);
                    lightViewport.Paste(destination);
                }
            }
            if (active && canvas.Contains(pointer) && (mouse.RightButton == ButtonState.Pressed || mouse.LeftButton == ButtonState.Pressed) &&
                (toolbar?.ContainsFocus == true || inspector?.ContainsFocus == true))
                ReturnToViewport();

            bool nightKey = keys.IsKeyDown(Keys.F6);
            if (nightKey && !nightKeyHeld && active && timeSlider != null)
                timeSlider.Value = timeSlider.Value < 18 * 60 ? 22 * 60 : 15 * 60;
            nightKeyHeld = nightKey;

            bool escape = keys.IsKeyDown(Keys.Escape);
            if (escape && !escapeHeld && active && stationList?.DroppedDown != true)
                lightViewport.Cancel();
            escapeHeld = escape;

            lightViewport.PlacementOverridesSelection = placementMode?.SelectedIndex is > 0;
            lightViewport.Draw(viewport, view, projection, eye, cameraTile, canvas, mouse, keys, active,
                !escape && stationList?.DroppedDown != true && axisSpace?.DroppedDown != true &&
                    weatherPicker?.DroppedDown != true && placementMode?.DroppedDown != true,
                point =>
                {
                    ReturnToViewport();
                    if (placementMode?.SelectedIndex == 3)
                    {
                        PickSignal(frame, viewport, point, view, projection);
                        return;
                    }
                    if (!frame.TryPickRouteSurface(graphicsDevice, viewport, point, out var hit)) return;
                    if (placementMode?.SelectedIndex == 4)
                    {
                        if (previewConsistPath == null) ChooseConsist();
                        if (previewConsistPath != null)
                            Interlocked.Exchange(ref pendingConsist, new ConsistPlacement(previewConsistPath,
                                new WorldLocation(cameraTile.X, cameraTile.Y, hit.X, hit.Y, -hit.Z), previewReverse.Checked));
                        return;
                    }
                    if (placementMode?.SelectedIndex is 1 or 2)
                    {
                        PlaceAlong(new WorldLocation(cameraTile.X, cameraTile.Y, hit.X, hit.Y, -hit.Z),
                            placementMode.SelectedIndex == 2, (int)placementCount.Value);
                        return;
                    }
                    var location = new WorldLocation(cameraTile.X, cameraTile.Y, hit.X, hit.Y + 5, -hit.Z);
                    location.Normalize();
                    lightViewport.SelectNew(new RouteLight
                    {
                        TileX = location.TileX, TileZ = location.TileZ, X = location.Location.X,
                        Y = location.Location.Y, Z = location.Location.Z,
                    });
                },
                toolbar != null ? pointerEvents.ToArray() : null);
            pointerEvents.Clear();
            cameraInputBlocked = stationList?.DroppedDown == true || axisSpace?.DroppedDown == true || inspector?.ContainsFocus == true ||
                weatherPicker?.DroppedDown == true || placementMode?.DroppedDown == true || lightViewport.IsBoxSelecting;
            inspector?.RefreshSelection();
            if (previewPlaybackButton != null)
            {
                previewPlaybackButton.Enabled = previewPlaced;
                previewPlaybackButton.Text = previewPlaying ? "Pause preview" : "Play preview";
            }
            if (copyButton != null)
            {
                copyButton.Enabled = lightViewport.CanCopy;
                pasteButton.Enabled = lightViewport.CanPaste;
                undoButton.Enabled = lightViewport.CanUndo;
                redoButton.Enabled = lightViewport.CanRedo;
            }
            if (previewPending)
            {
                // Input events can arrive several times within a frame. Rebuild the light index once.
                viewer.MaterialManager.ReloadRouteLights(file, logLoad: false);
                previewPending = false;
            }
        }

        void ChooseConsist()
        {
            var owner = toolbar?.FindForm();
            if (owner == null) return;
            using var picker = new OpenFileDialog
            {
                Title = "Choose a preview consist",
                Filter = "Train consists (*.con)|*.con",
                InitialDirectory = Path.Combine(viewer.Simulator.BasePath, "TRAINS", "CONSISTS"),
                CheckFileExists = true,
            };
            if (picker.ShowDialog(owner) != DialogResult.OK) return;
            previewConsistPath = picker.FileName;
            placementMode.SelectedIndex = 4;
            inspector?.SetStatus(dirty, Path.GetFileNameWithoutExtension(previewConsistPath) + " selected. Click a track to place it.");
        }

        void PlacePreviewTrain(string consistPath, WorldLocation hit, bool reverse)
        {
            var simulator = viewer.Simulator;
            try
            {
                var traveller = new Traveller(simulator.TSectionDat, simulator.TDB.TrackDB.TrackNodes, hit);
                if (WorldLocation.GetDistance2D(traveller.WorldLocation, hit).Length() > 9f)
                    throw new InvalidDataException("Click closer to the track.");
                if (reverse) traveller.ReverseDirection();
                var config = new ConsistFile(consistPath).Train.TrainCfg;
                if (config.WagonList.Count == 0) throw new InvalidDataException("The consist is empty.");
                var train = new Train(simulator) { TrainType = Train.TRAINTYPE.STATIC, RearTDBTraveller = traveller };
                foreach (var wagon in config.WagonList)
                {
                    string extension = wagon.IsEngine ? ".eng" : wagon.IsEOT ? ".eot" : ".wag";
                    string path = Path.Combine(simulator.BasePath, "TRAINS", wagon.IsEOT ? "ORTS_EOT" : "TRAINSET",
                        wagon.Folder, wagon.Name + extension);
                    if (!File.Exists(path)) throw new FileNotFoundException("Missing consist vehicle: " + wagon.Name + extension, path);
                    var car = RollingStockLoader.Load(simulator, train, path, initialize: false);
                    car.Flipped = wagon.Flip;
                    car.UiD = wagon.UiD;
                    car.CarID = "Preview - " + car.UiD;
                    car.FreightAnimations?.Load(wagon.LoadDataList);
                }

                // The clicked position is the head of the consist; extend the remaining cars behind it.
                float length = train.Cars.Sum(car => car.CarLengthM + 0.15f);
                if (Math.Abs(traveller.Move(-length)) > 0.1f)
                    throw new InvalidDataException("There is not enough track behind this point. Try Reverse or click another section.");
                train.CalculatePositionOfCars();
                RemovePreviewTrain();
                simulator.Trains.Add(train);
                previewTrain = train;
                previewPlaced = true;
                inspector?.SetStatus(dirty, $"{train.Cars.Count} vehicles placed for preview.");
            }
            catch (Exception error) when (error is IOException or TravellerInitializationException or FormatException or
                InvalidOperationException or ArgumentException or InvalidDataException or NullReferenceException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not place preview consist {0}: {1}", consistPath, error);
                inspector?.SetStatus(dirty, error.Message);
            }
        }

        void RemovePreviewTrain()
        {
            previewPlaying = false;
            previewPlaced = false;
            if (previewTrain != null)
            {
                viewer.Simulator.Trains.Remove(previewTrain);
                previewTrain = null;
            }
        }

        void PlaceAlong(WorldLocation hit, bool road, int count)
        {
            var simulator = viewer.Simulator;
            var nodes = road ? simulator.RDB?.RoadTrackDB?.TrackNodes : simulator.TDB?.TrackDB?.TrackNodes;
            if (nodes == null)
            {
                inspector?.SetStatus(dirty, road ? "This route has no road database." : "This route has no track database.");
                return;
            }

            Traveller traveller;
            try { traveller = new Traveller(simulator.TSectionDat, nodes, hit); }
            catch (TravellerInitializationException)
            {
                inspector?.SetStatus(dirty, road ? "Click near a road." : "Click near a track.");
                return;
            }

            var origin = traveller.WorldLocation;
            var offset = WorldLocation.GetDistance2D(origin, hit);
            float side = Vector2.Dot(offset, new Vector2(MathF.Cos(traveller.RotY), -MathF.Sin(traveller.RotY))) < 0 ? -1 : 1;
            var lights = new List<RouteLight>(count);
            for (int i = 0; i < count; i++)
            {
                var location = traveller.WorldLocation;
                float facing = traveller.RotY;
                location.Location.X += side * 5 * MathF.Cos(facing);
                location.Location.Z -= side * 5 * MathF.Sin(facing);
                location.Location.Y += 5;
                location.Normalize();
                lights.Add(new RouteLight
                {
                    TileX = location.TileX, TileZ = location.TileZ,
                    X = location.Location.X, Y = location.Location.Y, Z = location.Location.Z,
                });
                if (i + 1 < count && traveller.Move(30) > 0.01f) break;
            }
            lightViewport.SelectNew(lights.ToArray());
        }

        void PickSignal(RenderFrame frame, Viewport viewport, Point point, Matrix view, Matrix projection)
        {
            float nearest = 144f;
            bool? white = null;
            foreach (var lens in frame.EditorSignalLenses)
            {
                var screen = viewport.Project(lens.Position, projection, view, Matrix.Identity);
                if (screen.Z < 0 || screen.Z >= 1) continue;
                float distance = Vector2.DistanceSquared(new Vector2(screen.X, screen.Y), point.ToVector2());
                if (distance < nearest)
                {
                    nearest = distance;
                    white = lens.White;
                }
            }
            if (white.HasValue) EditSignal(white.Value);
        }

        void EditWeather()
        {
            ShowAppearanceEditor("Rainy-season surfaces", panel =>
            {
                AddWetSurface(panel, "Platform", file.PlatformWet);
                AddWetSurface(panel, "Train", file.TrainWet);
                AddWetSurface(panel, "Terrain and track", file.TerrainWet);
            });
        }

        void AddWetSurface(FlowLayoutPanel parent, string title, RouteWetSurface surface)
        {
            parent.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(4, 10, 0, 2) });
            AddAppearanceValue(parent, "Blur", surface.Blur, 3, value => surface.Blur = value);
            AddAppearanceValue(parent, "Reflection intensity", surface.Reflection, 3, value => surface.Reflection = value);
            AddAppearanceValue(parent, "Water amount", surface.Water, 2, value => surface.Water = value);
        }

        void EditSignal(bool white)
        {
            var profile = white ? file.WhiteSignals : file.MainSignals;
            ShowAppearanceEditor(white ? "White signal lights" : "Red, yellow and green signal lights", panel =>
            {
                AddAppearanceValue(panel, "Light intensity", profile.Intensity, 2, value => profile.Intensity = value);
                AddAppearanceValue(panel, "Fog scattering", profile.Fog, 3, value => profile.Fog = value);
            });
        }

        void AddAppearanceValue(FlowLayoutPanel parent, string label, float current, int maximum, Action<float> change)
        {
            var row = new FlowLayoutPanel { Width = 305, AutoSize = true };
            row.Controls.Add(new Label { Text = label, Width = 147, Margin = new Padding(3, 6, 0, 3) });
            var value = new NumericUpDown
            {
                AccessibleName = label, Width = 80, Maximum = maximum * 100, Increment = 5,
                Value = (decimal)Math.Clamp(float.IsFinite(current) ? current * 100 : 100, 0, maximum * 100),
            };
            value.ValueChanged += (_, _) =>
            {
                change((float)value.Value / 100);
                appearanceDirty = true;
                MarkDraftChanged();
            };
            row.Controls.Add(value);
            row.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(2, 5, 0, 0) });
            parent.Controls.Add(row);
        }

        void ShowAppearanceEditor(string title, Action<FlowLayoutPanel> populate)
        {
            settingsWindow?.Close();
            var owner = toolbar?.FindForm();
            if (owner == null) return;
            settingsWindow = new Form
            {
                Text = title, FormBorderStyle = FormBorderStyle.SizableToolWindow,
                StartPosition = FormStartPosition.Manual, Location = owner.PointToScreen(new System.Drawing.Point(14, 80)),
                ClientSize = new System.Drawing.Size(330, title == "Rainy-season surfaces" ? 410 : 145),
                ShowInTaskbar = false,
            };
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false, FlowDirection = FlowDirection.TopDown,
                Padding = new Padding(8),
            };
            populate(panel);
            var save = new Button { Text = "Save changes", AutoSize = true };
            save.Click += (_, _) => SaveChanges();
            panel.Controls.Add(save);
            settingsWindow.Controls.Add(panel);
            settingsWindow.Show(owner);
        }

        public void Dispose()
        {
            if (editorShortcuts != null) Application.RemoveMessageFilter(editorShortcuts);
            toolbar?.Dispose();
            inspector?.Dispose();
            settingsWindow?.Dispose();
            lightViewport.Dispose();
        }
    }
}