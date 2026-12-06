using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ORTS.Common;

namespace Orts.Viewer3D
{
    internal sealed class RouteLightViewport : IDisposable
    {
        readonly RouteLightFile file;
        readonly SpriteBatch sprites;
        readonly Texture2D pixel;
        readonly HashSet<RouteLight> selection = new HashSet<RouteLight>();
        readonly List<Marker> markers = new List<Marker>();
        readonly Action changed;
        readonly List<Edit> undo = new List<Edit>();
        readonly Stack<Edit> redo = new Stack<Edit>();
        RouteLight[] clipboard = Array.Empty<RouteLight>();
        LightChange[] dragChanges;
        int revision;
        int savedRevision;
        int nextRevision;
        readonly record struct LightChange(int Index, RouteLight Before, RouteLight After);
        sealed record Edit(LightChange[] Changes, int Before, int After, long Time, object MergeKey);
        readonly Action previewChanged;
        readonly Handle[] handles = new Handle[3];
        readonly Vector3[] axes = new Vector3[3];
        const int RotationSegments = 40;
        readonly Vector2[,] rotationRings = new Vector2[3, RotationSegments + 1];
        bool rotationRingsVisible;
        public bool RotateMode { get; set; }
        static readonly int[] HandleOrder = { 1, 2, 0 };
        const int FreeHandle = 3;
        Vector3? projectedPivot;
        static readonly Color[] AxisColors = { new Color(242, 72, 67), new Color(98, 222, 76), new Color(69, 149, 255) };
        static readonly Color SelectedColor = new Color(255, 170, 49);

        Viewport viewport;
        Matrix view;
        Matrix projection;
        Point cameraTile;
        Rectangle canvas;
        bool leftHeld;
        bool clickPending;
        bool boxing;
        bool add;
        bool toggle;
        Point start;
        Point pointer;
        int dragAxis = -1;
        (RouteLight Light, WorldLocation Position)[] dragLights;
        WorldLocation dragPivot;
        (RouteLight Light, float Heading, float Tilt, float Roll)[] dragOrientations;
        bool rotated;
        public bool PlacementOverridesSelection { get; set; }
        Point dragPrevious;
        Vector3 dragOffset;
        public bool ViewAxes { get; set; } = true;

        public int Count => selection.Count;
        public int Version { get; private set; }
        public RouteLight First => selection.FirstOrDefault();
        bool IsDragging => dragAxis >= 0 || boxing;
        public bool IsBoxSelecting => boxing;

        readonly struct Marker
        {
            public readonly RouteLight Light;
            public readonly Vector2 Screen;
            public readonly float Depth;

            public Marker(RouteLight light, Vector3 projected)
            {
                Light = light;
                Screen = new Vector2(projected.X, projected.Y);
                Depth = projected.Z;
            }
        }

        readonly struct Handle
        {
            public readonly Vector2 Start;
            public readonly Vector2 End;
            public readonly float MetresPerPixel;
            public readonly bool ScreenDrag;

            public Handle(Vector2 start, Vector2 end, float metresPerPixel, bool screenDrag)
            {
                Start = start;
                End = end;
                MetresPerPixel = metresPerPixel;
                ScreenDrag = screenDrag;
            }
        }

        public RouteLightViewport(RouteLightFile file, GraphicsDevice device, Action changed, Action previewChanged)
        {
            this.file = file;
            this.changed = changed;
            this.previewChanged = previewChanged;
            sprites = new SpriteBatch(device);
            pixel = new Texture2D(device, 1, 1);
            pixel.SetData(new[] { Color.White });
        }

        public bool CanCopy => selection.Count != 0;
        public bool CanPaste => clipboard.Length != 0;
        public bool CanUndo => undo.Count != 0;
        public bool CanRedo => redo.Count != 0;
        public bool IsDirty => revision != savedRevision;

        public void MarkSaved() => savedRevision = revision;

        public int Copy()
        {
            clipboard = file.Lights.Where(selection.Contains).Select(light => light.Duplicate()).ToArray();
            return clipboard.Length;
        }

        public void Paste(WorldLocation? destination)
        {
            if (!CanPaste) return;
            ResetPointer();
            var pivot = GetPivot(clipboard);
            var target = destination ?? pivot;
            var horizontal = WorldLocation.GetDistance2D(pivot, target);
            if (horizontal.LengthSquared() < 0.04f) horizontal.X += 2;
            var offset = new Vector3(horizontal.X, target.Location.Y - pivot.Location.Y, horizontal.Y);
            var copies = clipboard.Select(light =>
            {
                var copy = light.Duplicate();
                var position = light.Location;
                position.Location += offset;
                position.Location.Y = Math.Clamp(position.Location.Y, -10000, 10000);
                position.Normalize();
                SetLocation(copy, position);
                return copy;
            }).ToArray();
            AddLights(copies);
        }

        public void SelectNew(RouteLight next) => AddLights(new[] { next });
        public void SelectNew(RouteLight[] lights) => AddLights(lights);

        void AddLights(RouteLight[] lights)
        {
            int first = file.Lights.Count;
            file.Lights.AddRange(lights);
            selection.Clear();
            selection.UnionWith(lights);
            Record(lights.Select((light, index) => new LightChange(first + index, null, light.Duplicate())).ToArray());
            Version++;
        }

        public void RemoveSelected()
        {
            if (!CanCopy) return;
            var changes = CaptureSelection();
            file.Lights.RemoveAll(selection.Contains);
            selection.Clear();
            Record(changes);
            Version++;
        }

        public void UpdateSelected(Action<RouteLight> update)
        {
            if (!CanCopy) return;
            var changes = CaptureSelection();
            foreach (var light in selection) update(light);
            RecordModified(changes, update.Method);
        }

        LightChange[] CaptureSelection() => file.Lights.Select((light, index) => (light, index))
            .Where(item => selection.Contains(item.light))
            .Select(item => new LightChange(item.index, item.light.Duplicate(), null)).ToArray();

        void RecordModified(LightChange[] changes, object mergeKey = null)
        {
            if (changes.Length == 0) return;
            Record(changes.Select(change => new LightChange(change.Index, change.Before,
                file.Lights[change.Index].Duplicate())).ToArray(), mergeKey);
        }

        void Record(LightChange[] changes, object mergeKey = null)
        {
            long now = Environment.TickCount64;
            var previous = undo.Count > 0 ? undo[^1] : null;
            int next = ++nextRevision;
            if (mergeKey != null && previous != null && Equals(previous.MergeKey, mergeKey) &&
                revision != savedRevision && redo.Count == 0 && now - previous.Time <= 500 &&
                previous.Changes.Select(change => change.Index).SequenceEqual(changes.Select(change => change.Index)))
            {
                for (int i = 0; i < changes.Length; i++)
                    changes[i] = new LightChange(changes[i].Index, previous.Changes[i].Before, changes[i].After);
                undo[^1] = new Edit(changes, previous.Before, next, now, mergeKey);
            }
            else
            {
                undo.Add(new Edit(changes, revision, next, now, mergeKey));
                if (undo.Count > 128) undo.RemoveAt(0);
            }
            redo.Clear();
            revision = next;
            changed();
        }

        public void Undo()
        {
            if (!CanUndo) return;
            ResetPointer();
            var edit = undo[^1];
            undo.RemoveAt(undo.Count - 1);
            redo.Push(edit);
            ApplyEdit(edit, false);
        }

        public void Redo()
        {
            if (!CanRedo) return;
            ResetPointer();
            var edit = redo.Pop();
            undo.Add(edit);
            ApplyEdit(edit, true);
        }

        void ApplyEdit(Edit edit, bool forward)
        {
            selection.Clear();
            for (int i = edit.Changes.Length - 1; i >= 0; i--)
            {
                var change = edit.Changes[i];
                var previous = forward ? change.Before : change.After;
                if (previous != null) file.Lights.RemoveAt(change.Index);
            }
            foreach (var change in edit.Changes)
            {
                var desired = forward ? change.After : change.Before;
                if (desired == null) continue;
                var light = desired.Duplicate();
                file.Lights.Insert(change.Index, light);
                selection.Add(light);
            }
            revision = forward ? edit.After : edit.Before;
            Version++;
            changed();
        }

        public bool Cancel()
        {
            if (!clickPending && !IsDragging && selection.Count == 0) return false;
            if (clickPending || IsDragging)
                ResetPointer();
            else
            {
                selection.Clear();
                Version++;
            }
            return true;
        }

        public bool TryGetPivot(out WorldLocation pivot)
        {
            pivot = WorldLocation.None;
            if (selection.Count == 0) return false;
            pivot = GetPivot(selection);
            return true;
        }

        static WorldLocation GetPivot(IReadOnlyCollection<RouteLight> lights)
        {
            var first = lights.First().Location;
            var sum = Vector3.Zero;
            foreach (var light in lights)
            {
                var location = light.Location;
                var distance = WorldLocation.GetDistance2D(first, location);
                sum += new Vector3(distance.X, light.Y - first.Location.Y, distance.Y);
            }
            first.Location += sum / lights.Count;
            first.Normalize();
            return first;
        }

        public void MoveTo(WorldLocation destination)
        {
            if (!TryGetPivot(out var pivot)) return;
            var horizontal = WorldLocation.GetDistance2D(pivot, destination);
            Move(new Vector3(horizontal.X, destination.Location.Y - pivot.Location.Y, horizontal.Y));
        }

        void Move(Vector3 delta)
        {
            if (delta.LengthSquared() < 0.000001f) return;
            var changes = CaptureSelection();
            foreach (var light in selection)
            {
                var moved = light.Location;
                moved.Location += delta;
                moved.Location.Y = Math.Clamp(moved.Location.Y, -10000, 10000);
                moved.Normalize();
                SetLocation(light, moved);
            }
            RecordModified(changes, nameof(MoveTo));
            Version++;
        }

        static void SetLocation(RouteLight light, WorldLocation location)
        {
            light.TileX = location.TileX;
            light.TileZ = location.TileZ;
            light.X = location.Location.X;
            light.Y = location.Location.Y;
            light.Z = location.Location.Z;
        }

        Vector3 ToWorld(WorldLocation location) => new Vector3(
            location.Location.X + (location.TileX - cameraTile.X) * 2048f,
            location.Location.Y, -location.Location.Z - (location.TileZ - cameraTile.Y) * 2048f);

        bool Project(Vector3 world, out Vector3 screen)
        {
            screen = viewport.Project(world, projection, view, Matrix.Identity);
            return screen.Z >= 0 && screen.Z < 1 && float.IsFinite(screen.X) && float.IsFinite(screen.Y);
        }

        public void Draw(Viewport viewPort, Matrix viewMatrix, Matrix projectionMatrix, Vector3 eye, Point tile, Rectangle bounds,
            MouseState mouse, KeyboardState keys, bool active, bool enabled, Action<Point> place,
            IEnumerable<(Point Point, bool Down, bool Toggle, bool Add)> events = null)
        {
            viewport = viewPort;
            view = viewMatrix;
            GetAxes(view, ViewAxes, axes);
            if (First is RouteLight selected)
            {
                var rotation = Matrix.CreateRotationX(MathHelper.PiOver2) * selected.Orientation;
                for (int axis = 0; axis < axes.Length; axis++)
                    axes[axis] = Vector3.TransformNormal(axes[axis], rotation);
            }
            projection = projectionMatrix;
            cameraTile = tile;
            canvas = bounds;
            pointer = new Point(mouse.X, mouse.Y);
            bool left = mouse.LeftButton == ButtonState.Pressed;
            if (!active || !enabled)
            {
                ResetPointer();
                leftHeld = left;
            }

            UpdateProjection(eye);
            if (active && enabled)
            {
                if (events != null)
                {
                    foreach (var input in events)
                        ProcessPointer(input.Point, input.Down, input.Toggle, input.Add, place, eye);
                }
                else if (left != leftHeld)
                {
                    ProcessPointer(pointer, left, keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl),
                        keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift), place, eye);
                }

                pointer = new Point(mouse.X, mouse.Y);
                if (leftHeld && dragAxis >= 0)
                {
                    UpdateAxisDrag();
                    UpdateProjection(eye);
                }
                else if (leftHeld && clickPending && Vector2.DistanceSquared(start.ToVector2(), pointer.ToVector2()) >= 25)
                    boxing = true;
            }

            DrawOverlay();
        }

        void ProcessPointer(Point at, bool down, bool control, bool shift, Action<Point> place, Vector3 eye)
        {
            pointer = at;
            leftHeld = down;
            if (down)
            {
                if (!canvas.Contains(at)) return;
                start = at;
                toggle = control;
                add = shift;
                int axis = !PlacementOverridesSelection && !toggle && !add ? HitHandle(at.ToVector2()) : -1;
                if (axis >= 0) BeginAxisDrag(axis);
                else clickPending = true;
                return;
            }

            if (dragAxis >= 0)
            {
                UpdateAxisDrag();
                if (dragOffset != Vector3.Zero || rotated) RecordModified(dragChanges);
                dragOrientations = null;
                dragLights = null;
            }
            else if (boxing || clickPending && Vector2.DistanceSquared(start.ToVector2(), at.ToVector2()) >= 25)
                SelectBox(SelectionBox());
            else if (clickPending && canvas.Contains(at))
                SelectClick(place);
            ResetPointer();
            UpdateProjection(eye);
        }

        void UpdateProjection(Vector3 eye)
        {
            markers.Clear();
            foreach (var light in file.Lights)
            {
                var world = ToWorld(light.Location);
                if (Vector3.DistanceSquared(eye, world) > 550 * 550 || !Project(world, out var screen)) continue;
                if (canvas.Contains((int)screen.X, (int)screen.Y))
                    markers.Add(new Marker(light, screen));
            }

            Array.Clear(handles, 0, handles.Length);
            projectedPivot = null;
            rotationRingsVisible = false;
            if (!TryGetPivot(out var pivot)) return;
            var origin = ToWorld(pivot);
            if (!Project(origin, out var center) || !canvas.Contains((int)center.X, (int)center.Y)) return;
            float depth = -Vector3.Transform(origin, view).Z;
            float worldLength = MathHelper.Clamp(180 * depth / (viewport.Height * projection.M22), 0.2f, 80f);
            projectedPivot = center;
            var from = new Vector2(center.X, center.Y);
            if (RotateMode)
            {
                rotationRingsVisible = true;
                for (int axis = 0; axis < 3; axis++)
                {
                    for (int sample = 0; sample <= RotationSegments; sample++)
                    {
                        float angle = MathHelper.TwoPi * sample / RotationSegments;
                        var circle = axes[(axis + 1) % 3] * MathF.Cos(angle) + axes[(axis + 2) % 3] * MathF.Sin(angle);
                        Project(origin + circle * worldLength * (0.67f + axis * 0.09f), out var screen);
                        rotationRings[axis, sample] = new Vector2(screen.X, screen.Y);
                    }
                }
                return;
            }

            foreach (int axis in HandleOrder)
            {
                bool visible = Project(origin + axes[axis] * worldLength, out var endpoint);
                var tangent = new Vector2(endpoint.X, endpoint.Y) - from;
                float length = tangent.Length();
                bool screenDrag = !visible || length < 20 || DirectionTaken(tangent / length, from);
                // An axis pointing into the camera has no usable projected direction.
                // Give it a screen-space handle until the camera angle opens up again.
                var direction = screenDrag ? SpareHandleDirection(axis, from) : tangent / length;
                float scale = worldLength / (screenDrag ? 64 : length);
                var to = HandleEnd(from, direction);
                if (Vector2.DistanceSquared(from, to) < 196)
                {
                    to = HandleEnd(from, -direction);
                    scale = -scale;
                }
                if (Vector2.DistanceSquared(from, to) >= 64)
                    handles[axis] = new Handle(from, to, scale, screenDrag);
            }
        }

        Vector2 HandleEnd(Vector2 origin, Vector2 direction) => Vector2.Clamp(origin + direction * 70,
            new Vector2(canvas.Left + 5, canvas.Top + 5), new Vector2(canvas.Right - 5, canvas.Bottom - 5));

        Vector2 SpareHandleDirection(int axis, Vector2 origin)
        {
            // Choose a free direction so near-on-axis handles remain individually selectable.
            var direction = axis == 1 ? -Vector2.UnitY : axis == 0 && ViewAxes ? Vector2.UnitY :
                axis == 0 ? Vector2.UnitX : -Vector2.UnitX;
            for (int attempt = 0; attempt < 8 && DirectionTaken(direction, origin); attempt++)
                direction = Vector2.Transform(direction, Matrix.CreateRotationZ(MathHelper.PiOver4));
            return direction;
        }

        bool DirectionTaken(Vector2 direction, Vector2 origin)
        {
            foreach (var handle in handles)
                if (handle.MetresPerPixel != 0 &&
                    Vector2.Dot(direction, Vector2.Normalize(handle.End - origin)) > 0.88f) return true;
            return false;
        }

        internal static void GetAxes(Matrix view, bool relative, Vector3[] axes)
        {
            // The blue handle is camera-left on the horizontal plane, even with camera pitch.
            var left = Vector3.Normalize(new Vector3(-view.M11, 0, -view.M31));
            axes[0] = relative ? new Vector3(-left.Z, 0, left.X) : Vector3.Right;
            axes[1] = Vector3.Up;
            axes[2] = relative ? left : Vector3.Forward;
        }

        int HitHandle(Vector2 at)
        {
            if (RotateMode)
            {
                int ring = -1;
                float nearest = 64f;
                if (!rotationRingsVisible) return ring;
                for (int axis = 0; axis < 3; axis++)
                {
                    for (int sample = 0; sample < RotationSegments; sample++)
                    {
                        var a = rotationRings[axis, sample];
                        var segment = rotationRings[axis, sample + 1] - a;
                        float along = Math.Clamp(Vector2.Dot(at - a, segment) / Math.Max(0.001f, segment.LengthSquared()), 0f, 1f);
                        float distance = Vector2.DistanceSquared(at, a + along * segment);
                        if (distance < nearest)
                        {
                            nearest = distance;
                            ring = axis;
                        }
                    }
                }
                return ring;
            }

            if (projectedPivot is Vector3 center && Vector2.DistanceSquared(at, new Vector2(center.X, center.Y)) <= 100)
                return FreeHandle;
            int hit = -1;
            float best = 81;
            for (int i = 0; i < handles.Length; i++)
            {
                var handle = handles[i];
                var line = handle.End - handle.Start;
                if (handle.MetresPerPixel == 0 || Vector2.DistanceSquared(at, handle.Start) < 100) continue;
                float along = MathHelper.Clamp(Vector2.Dot(at - handle.Start, line) / line.LengthSquared(), 0, 1);
                float distance = Vector2.DistanceSquared(at, handle.Start + along * line);
                if (distance < best)
                {
                    best = distance;
                    hit = i;
                }
            }
            return hit;
        }

        void BeginAxisDrag(int axis)
        {
            TryGetPivot(out dragPivot);
            dragAxis = axis;
            dragChanges = CaptureSelection();
            if (RotateMode) dragOrientations = selection.Select(light => (light, light.Heading, light.Tilt, light.Roll)).ToArray();
            dragLights = selection.Select(light => (light, light.Location)).ToArray();
            dragPrevious = start;
            dragOffset = Vector3.Zero;
        }

        bool TryAxisParameter(Point point, out float distance)
        {
            var near = viewport.Unproject(new Vector3(point.X, point.Y, 0), projection, view, Matrix.Identity);
            var far = viewport.Unproject(new Vector3(point.X, point.Y, 1), projection, view, Matrix.Identity);
            return TryAxisParameter(ToWorld(dragPivot), axes[dragAxis], near, Vector3.Normalize(far - near), out distance);
        }

        internal static bool TryAxisParameter(Vector3 origin, Vector3 axis, Vector3 rayOrigin, Vector3 rayDirection, out float distance)
        {
            var delta = rayOrigin - origin;
            float alignment = Vector3.Dot(axis, rayDirection);
            float denominator = 1 - alignment * alignment;
            distance = 0;
            if (denominator < 0.002f) return false;
            distance = (Vector3.Dot(axis, delta) - alignment * Vector3.Dot(rayDirection, delta)) / denominator;
            return float.IsFinite(distance);
        }

        void UpdateAxisDrag()
        {
            var end = new Point(Math.Clamp(pointer.X, canvas.Left, canvas.Right - 1),
                Math.Clamp(pointer.Y, canvas.Top, canvas.Bottom - 1));
            if (end == dragPrevious) return;

            if (RotateMode)
            {
                var center = projectedPivot.GetValueOrDefault();
                var pivot = new Vector2(center.X, center.Y);
                var from = dragPrevious.ToVector2() - pivot;
                var to = end.ToVector2() - pivot;
                float angle = MathF.Atan2(from.X * to.Y - from.Y * to.X, Vector2.Dot(from, to));
                float facing = Vector3.TransformNormal(axes[dragAxis], view).Z;
                if (Math.Abs(facing) < 0.18f)
                    angle = (end.X - dragPrevious.X - end.Y + dragPrevious.Y) * 0.012f;
                else
                    angle *= -Math.Sign(facing);
                dragPrevious = end;
                var rotate = Matrix.CreateFromAxisAngle(Vector3.Normalize(axes[dragAxis]), angle);
                foreach (var light in selection)
                    light.SetOrientation(light.Orientation * rotate);
                rotated |= Math.Abs(angle) > 0.0001f;
                Version++;
                previewChanged();
                return;
            }

            Vector3 movement;
            if (dragAxis == FreeHandle)
            {
                if (!Project(ToWorld(dragPivot) + dragOffset, out var projected)) return;
                movement = FreeMoveDelta(viewport, view, projection, projected.Z, dragPrevious, end);
            }
            else
            {
                var handle = handles[dragAxis];
                if (handle.MetresPerPixel == 0) return;
                float delta = Vector2.Dot(end.ToVector2() - dragPrevious.ToVector2(), Vector2.Normalize(handle.End - handle.Start)) *
                    handle.MetresPerPixel;
                if (!handle.ScreenDrag && TryAxisParameter(dragPrevious, out float before) && TryAxisParameter(end, out float after))
                    delta = after - before;
                movement = axes[dragAxis] * delta;
            }
            dragPrevious = end;
            var nextOffset = dragOffset + movement;
            float distance = nextOffset.Length();
            if (!float.IsFinite(distance) || nextOffset == dragOffset) return;
            dragOffset = distance > 500 ? nextOffset * (500 / distance) : nextOffset;
            var offset = dragOffset;
            offset.Z = -offset.Z; // The renderer inverts MSTS Z.
            foreach (var (light, original) in dragLights)
            {
                var position = original;
                position.Location += offset;
                position.Location.Y = Math.Clamp(position.Location.Y, -10000, 10000);
                position.Normalize();
                SetLocation(light, position);
            }
            Version++;
            previewChanged();
        }

        internal static Vector3 FreeMoveDelta(Viewport viewport, Matrix view, Matrix projection, float depth, Point from, Point to) =>
            viewport.Unproject(new Vector3(to.X, to.Y, depth), projection, view, Matrix.Identity) -
            viewport.Unproject(new Vector3(from.X, from.Y, depth), projection, view, Matrix.Identity);

        Rectangle SelectionBox()
        {
            int x = Math.Clamp(pointer.X, canvas.Left, canvas.Right - 1);
            int y = Math.Clamp(pointer.Y, canvas.Top, canvas.Bottom - 1);
            return new Rectangle(Math.Min(start.X, x), Math.Min(start.Y, y), Math.Abs(start.X - x) + 1, Math.Abs(start.Y - y) + 1);
        }

        void SelectBox(Rectangle box)
        {
            if (!add && !toggle) selection.Clear();
            foreach (var marker in markers)
                if (box.Contains((int)marker.Screen.X, (int)marker.Screen.Y))
                    Select(marker.Light);
            Version++;
        }

        void SelectClick(Action<Point> place)
        {
            RouteLight picked = null;
            float best = 11 * 11, depth = 1;
            foreach (var marker in markers)
            {
                float distance = Vector2.DistanceSquared(marker.Screen, pointer.ToVector2());
                if (distance > best || distance == best && marker.Depth >= depth) continue;
                best = distance;
                depth = marker.Depth;
                picked = marker.Light;
            }

            if (PlacementOverridesSelection && !add && !toggle)
            {
                place(pointer);
                return;
            }

            bool hadSelection = selection.Count > 0;
            if (!add && !toggle) selection.Clear();
            if (picked != null) Select(picked);
            else if (!add && !toggle && !hadSelection) place(pointer);
            Version++;
        }

        void Select(RouteLight light)
        {
            if (!toggle || add || !selection.Remove(light)) selection.Add(light);
        }

        void ResetPointer()
        {
            if (dragLights != null && dragOffset != Vector3.Zero)
            {
                foreach (var (light, position) in dragLights) SetLocation(light, position);
                Version++;
                previewChanged();
            }
            if (rotated && dragOrientations != null)
            {
                foreach (var (light, heading, tilt, roll) in dragOrientations)
                {
                    light.Heading = heading;
                    light.Tilt = tilt;
                    light.Roll = roll;
                }
                Version++;
                previewChanged();
            }
            rotated = false;
            dragOrientations = null;
            dragLights = null;
            dragChanges = null;
            clickPending = boxing = false;
            dragAxis = -1;
            dragOffset = Vector3.Zero;
        }

        void DrawOverlay()
        {
            sprites.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None);
            var box = boxing ? SelectionBox() : Rectangle.Empty;
            foreach (var marker in markers)
            {
                bool selected = selection.Contains(marker.Light);
                int x = (int)marker.Screen.X, y = (int)marker.Screen.Y;
                if (boxing)
                {
                    bool inside = box.Contains(x, y);
                    if (!add && !toggle) selected = inside;
                    else if (inside) selected = add || !selected;
                }
                int size = selected ? 9 : 5;
                sprites.Draw(pixel, new Rectangle(x - size / 2 - 2, y - size / 2 - 2, size + 4, size + 4), Color.Black);
                sprites.Draw(pixel, new Rectangle(x - size / 2, y - size / 2, size, size),
                    selected ? SelectedColor : marker.Light.Platform == null ? marker.Light.Color : Color.LightGreen);
            }

            for (int i = 0; i < handles.Length; i++)
            {
                var handle = handles[i];
                if (handle.MetresPerPixel == 0) continue;
                bool highlighted = i == dragAxis || dragAxis < 0 && HitHandle(pointer.ToVector2()) == i;
                var color = highlighted ? Color.Lerp(AxisColors[i], Color.White, 0.42f) : AxisColors[i];
                var direction = Vector2.Normalize(handle.End - handle.Start);
                var perpendicular = new Vector2(-direction.Y, direction.X);
                DrawLine(handle.Start, handle.End, 7, Color.Black);
                DrawLine(handle.Start, handle.End, 4, color);
                DrawLine(handle.End - direction * 10 + perpendicular * 5, handle.End, 3, color);
                DrawLine(handle.End - direction * 10 - perpendicular * 5, handle.End, 3, color);
            }

            if (rotationRingsVisible)
            {
                int hovered = HitHandle(pointer.ToVector2());
                for (int axis = 0; axis < 3; axis++)
                    for (int sample = 0; sample < RotationSegments; sample++)
                        DrawLine(rotationRings[axis, sample], rotationRings[axis, sample + 1], 3,
                            axis == dragAxis || axis == hovered ? Color.Lerp(AxisColors[axis], Color.White, 0.55f) : AxisColors[axis]);
            }

            if (!RotateMode && projectedPivot is Vector3 pivot)
            {
                int x = (int)pivot.X, y = (int)pivot.Y;
                sprites.Draw(pixel, new Rectangle(x - 8, y - 8, 16, 16), Color.Black);
                var centreColor = dragAxis == FreeHandle || HitHandle(pointer.ToVector2()) == FreeHandle
                    ? SelectedColor : Color.White;
                sprites.Draw(pixel, new Rectangle(x - 6, y - 6, 12, 12), centreColor);
            }

            if (boxing)
            {
                sprites.Draw(pixel, box, new Color(255, 170, 49, 38));
                var a = new Vector2(box.Left, box.Top);
                var b = new Vector2(box.Right, box.Bottom);
                DrawLine(a, new Vector2(b.X, a.Y), 1, SelectedColor);
                DrawLine(a, new Vector2(a.X, b.Y), 1, SelectedColor);
                DrawLine(new Vector2(b.X, a.Y), b, 1, SelectedColor);
                DrawLine(new Vector2(a.X, b.Y), b, 1, SelectedColor);
            }
            sprites.End();
        }

        void DrawLine(Vector2 from, Vector2 to, float width, Color color)
        {
            var delta = to - from;
            sprites.Draw(pixel, from, null, color, MathF.Atan2(delta.Y, delta.X),
                new Vector2(0, 0.5f), new Vector2(delta.Length(), width), SpriteEffects.None, 0);
        }

        public void Dispose()
        {
            pixel.Dispose();
            sprites.Dispose();
        }
    }
}
