using System;
using System.Diagnostics;
using System.Windows.Forms;
using SmartSystemMenu.Native.Enums;
using SmartSystemMenu.Native.Structs;
using SmartSystemMenu.Settings;
using SmartSystemMenu.Utils;
using static SmartSystemMenu.Native.Constants;
using static SmartSystemMenu.Native.User32;

namespace SmartSystemMenu
{
    enum ContentFitResult
    {
        Fitted,
        Unavailable,
        FullscreenExitFailed,
        SizeRestricted,
        Cancelled
    }

    sealed class WindowContentFit : IDisposable
    {
        private const int WaitForLayoutMs = 1200;
        private const int WaitForFullscreenMs = 2800;
        private const byte EscapeKey = 0x1B;
        private const byte F11Key = 0x7A;
        private const byte AltKey = 0x12;
        private const byte EnterKey = 0x0D;
        private const uint KeyUp = 0x0002;

        private readonly Window _window;
        private readonly ContentAreaProfile _profile;
        private readonly bool _useEdgePreset;
        private readonly Action<ContentFitResult> _finished;
        private readonly Timer _timer;
        private readonly Stopwatch _elapsed = new Stopwatch();
        private readonly int _processId;
        private Rect _screen;
        private Rect _anchor;
        private Rect _originalContent;
        private long _exitKeySentAt = -1;
        private long _fitStartedAt = -1;
        private bool _escapeSent;
        private bool _restoreRequested;

        public WindowContentFit(Window window, ContentAreaProfile profile, bool useEdgePreset, Action<ContentFitResult> finished)
        {
            _window = window;
            _profile = profile;
            _useEdgePreset = useEdgePreset;
            _finished = finished;
            GetWindowThreadProcessId(window.Handle, out _processId);
            _timer = new Timer { Interval = 80 };
            _timer.Tick += Tick;
        }

        public void Start()
        {
            _elapsed.Start();
            _timer.Start();
        }

        public void Dispose()
        {
            _timer.Dispose();
        }

        private void Tick(object sender, EventArgs e)
        {
            ContentFitResult? result;
            var dpiContext = Window.EnterResizeDpiContext();
            try
            {
                result = Advance();
            }
            finally
            {
                Window.RestoreResizeDpiContext(dpiContext);
            }

            if (result.HasValue)
            {
                Dispose();
                _finished(result.Value);
            }
        }

        private ContentFitResult? Advance()
        {
            var handle = _window.Handle;
            if (!IsWindowVisible(handle) || GetWindowThreadProcessId(handle, out var processId) == 0 || processId != _processId)
            {
                return ContentFitResult.Cancelled;
            }

            var frame = WindowUtils.GetWindowRectWithoutMargins(handle);
            if (!WindowContentArea.IsValid(frame) || !WindowContentArea.TryGetMonitorBounds(handle, out var currentScreen))
            {
                return ContentFitResult.Unavailable;
            }

            bool hasContent = TryGetOffsets(frame, out var offsets);
            bool fullscreen = WindowContentArea.IsFullscreen(handle, frame, currentScreen) ||
                (_useEdgePreset && hasContent && WindowContentArea.Contains(WindowContentArea.Inset(frame, offsets), currentScreen));

            if (!WindowContentArea.IsValid(_originalContent))
            {
                if (!hasContent && !fullscreen)
                {
                    return _elapsed.ElapsedMilliseconds >= WaitForLayoutMs ? ContentFitResult.Unavailable : null;
                }
                _screen = currentScreen;
                _anchor = frame;
                _originalContent = fullscreen && !_useEdgePreset || !hasContent
                    ? frame : WindowContentArea.Inset(frame, offsets);
            }

            if (fullscreen && _fitStartedAt < 0)
            {
                return LeaveFullscreen(handle);
            }

            if (IsZoomed(handle) && !_restoreRequested)
            {
                ShowWindow(handle, (int)WindowShowStyle.Restore);
                _restoreRequested = true;
                return null;
            }

            if (_fitStartedAt < 0)
            {
                _fitStartedAt = _elapsed.ElapsedMilliseconds;
            }

            var target = hasContent ? CalculateFrame(_screen, _anchor, _originalContent.Width, _originalContent.Height, offsets) : default;
            bool hasTarget = WindowContentArea.IsValid(target);
            if (hasTarget && !IsZoomed(handle) && WindowContentArea.Contains(_screen, frame) && MatchesContentSize(frame, target, offsets))
            {
                return ContentFitResult.Fitted;
            }

            if (_elapsed.ElapsedMilliseconds - _fitStartedAt >= WaitForLayoutMs)
            {
                if (!WindowContentArea.Contains(_screen, frame))
                {
                    // Keep the window visible even when the application rejects the requested aspect ratio.
                    ApplyFrame(PlaceFrame(_screen, _anchor, Math.Min(frame.Width, _screen.Width), Math.Min(frame.Height, _screen.Height)));
                }
                return hasContent ? ContentFitResult.SizeRestricted : ContentFitResult.Unavailable;
            }

            if (hasTarget && !IsZoomed(handle))
            {
                ApplyFrame(target);
            }
            return null;
        }

        private bool TryGetOffsets(Rect frame, out Rect offsets)
        {
            if (_useEdgePreset)
            {
                return WindowContentArea.TryGetEdgeOffsets(_window.Handle, frame, out offsets);
            }
            offsets = _profile.OffsetsAtDpi(WindowContentArea.GetDpi(_window.Handle));
            return WindowContentArea.IsValid(WindowContentArea.Inset(frame, offsets));
        }

        private bool MatchesContentSize(Rect frame, Rect target, Rect offsets)
        {
            var content = WindowContentArea.Inset(frame, offsets);
            var expected = WindowContentArea.Inset(target, offsets);
            // Chromium converts layout units to physical pixels at the current scale.
            int widthTolerance = _useEdgePreset ? 1 : 0;
            int heightToleranceTimes16 = _useEdgePreset ? 16 : 8;
            return Math.Abs(content.Width - expected.Width) <= widthTolerance &&
                Math.Abs(content.Width * 9L - content.Height * 16L) <= heightToleranceTimes16;
        }

        private ContentFitResult? LeaveFullscreen(IntPtr handle)
        {
            long now = _elapsed.ElapsedMilliseconds;
            if (now >= WaitForFullscreenMs)
            {
                return GetForegroundWindow() == handle ? ContentFitResult.FullscreenExitFailed : ContentFitResult.Cancelled;
            }
            if (GetForegroundWindow() != handle || IsKeyDown(0x10) || IsKeyDown(0x11) || IsKeyDown(AltKey) ||
                IsKeyDown(0x5B) || IsKeyDown(0x5C))
            {
                return null;
            }
            if (_exitKeySentAt < 0)
            {
                _exitKeySentAt = now;
                SendExitKey(_useEdgePreset ? FullscreenExitKey.F11 : _profile.ExitKey);
            }
            else if (_useEdgePreset && !_escapeSent && now - _exitKeySentAt >= 800)
            {
                _escapeSent = true;
                PressKey(EscapeKey);
            }
            return null;
        }

        private static bool IsKeyDown(byte key) => (GetAsyncKeyState(key) & 0x8000) != 0;

        private static void SendExitKey(FullscreenExitKey key)
        {
            switch (key)
            {
                case FullscreenExitKey.F11:
                    PressKey(F11Key);
                    break;
                case FullscreenExitKey.AltEnter:
                    keybd_event(AltKey, 0, 0, UIntPtr.Zero);
                    PressKey(EnterKey);
                    keybd_event(AltKey, 0, KeyUp, UIntPtr.Zero);
                    break;
                default:
                    PressKey(EscapeKey);
                    break;
            }
        }

        private static void PressKey(byte key)
        {
            keybd_event(key, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, KeyUp, UIntPtr.Zero);
        }

        internal static Rect CalculateFrame(Rect screen, Rect anchor, int originalWidth, int originalHeight, Rect offsets)
        {
            int extraWidth = offsets.Left + offsets.Right;
            int extraHeight = offsets.Top + offsets.Bottom;
            int maxContentWidth = screen.Width - extraWidth;
            int maxContentHeight = screen.Height - extraHeight;
            if (maxContentWidth <= 0 || maxContentHeight <= 0)
            {
                return default;
            }

            int width = Math.Min(originalWidth, maxContentWidth);
            int height = HeightAt16By9(width);
            if (height > maxContentHeight)
            {
                int keptHeight = Math.Min(originalHeight, maxContentHeight);
                int widthFromHeight = (int)((keptHeight * 16L + 4) / 9);
                width = Math.Min(width, widthFromHeight);
                height = HeightAt16By9(width);
            }

            return PlaceFrame(screen, anchor, width + extraWidth, height + extraHeight);
        }

        private static int HeightAt16By9(int width) => (int)((width * 9L + 8) / 16);

        private static Rect PlaceFrame(Rect screen, Rect anchor, int width, int height)
        {
            int left = Math.Max(screen.Left, Math.Min(anchor.Left, screen.Right - width));
            int top = Math.Max(screen.Top, Math.Min(anchor.Top, screen.Bottom - height));
            return new Rect { Left = left, Top = top, Right = left + width, Bottom = top + height };
        }

        private void ApplyFrame(Rect frame) =>
            _window.SetSize(WindowSizerType.WindowWithoutMargins, frame.Width, frame.Height, frame.Left, frame.Top);
    }
}
