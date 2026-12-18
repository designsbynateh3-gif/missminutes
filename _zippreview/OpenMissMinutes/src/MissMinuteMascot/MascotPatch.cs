using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace MissMinuteMascot
{
    public static class MascotPatch
    {
        internal static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MissMinutePet", "mascot.log");

        private static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                File.AppendAllText(MascotPatch.LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
            }
            catch { }
        }

        public static void Install(object target)
        {
            try
            {
                if (!(target is UserControl mascot)) return;
                if (!(mascot.Content is Panel root)) return;

                // Hide the original lobster drawing but keep it in the tree so the original control stays valid.
                foreach (UIElement child in root.Children)
                {
                    child.Visibility = Visibility.Collapsed;
                    child.IsHitTestVisible = false;
                }

                // One image, one pixel buffer. Frames are copied into the same bitmap in place,
                // so the image surface never changes and nothing ever flashes blank or transparent.
                var bitmap = new WriteableBitmap(192, 208);
                var image = new Image
                {
                    Width = 180,
                    Height = 180,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                    Opacity = 1,
                    Source = bitmap
                };

                var host = new Grid
                {
                    Width = 180,
                    Height = 180,
                    Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0))
                };
                host.Children.Add(image);
                root.Children.Add(host);

                // Stop the original hidden animation to save CPU.
                try
                {
                    var animProp = target.GetType().GetProperty("IsAnimationEnabled");
                    animProp?.SetValue(target, false);
                }
                catch { }

                var animator = new MascotAnimator(mascot, bitmap);
                animator.Start();
                Log("installed on " + target.GetType().FullName);
            }
            catch (Exception ex)
            {
                Log("install failed: " + ex);
            }
        }
    }

    internal sealed class MascotAnimator
    {
        private const int FrameW = 192;
        private const int FrameH = 208;
        private const int FrameBytes = FrameW * FrameH * 4;

        // All authored sequences run at 40 ms per frame (25 fps).
        private const double StepMs = 40;

        // Frame ranges produced by tools/build_frames.py
        private static readonly int[] IdleSeq = Range(300, 25);
        private static readonly int[] WorkingSeq = Range(330, 19);
        private static readonly int[] ThinkingSeq = Range(350, 24);
        private static readonly int[] HappySeq = Range(380, 12);
        private static readonly int[] ErrorSeq = Range(400, 36);
        private static readonly int[] WarningSeq = Range(440, 40);
        private static readonly int[] SleepySeq = { 770 };

        private static readonly int[] SweetDarkQuirk = Range(490, 45);
        private static readonly int[] WaveQuirk = Range(540, 44);
        private static readonly int[] SnoopQuirk = Range(660, 56);
        private static readonly int[] SideEyeQuirk = Range(720, 46);
        private static readonly int[] TadaQuirk = Range(800, 40);
        private static readonly int[] GiggleQuirk = Range(840, 44);
        private static readonly int[] TeaQuirk = Range(1200, 66);
        private static readonly int[] GazeFollowQuirk = Range(1300, 80);
        private static readonly int[] JealousQuirk = Range(1380, 50);
        private static readonly int[] SpeakingSeq = Range(1440, 25);
        private static readonly int[] ListeningSeq = Range(1470, 25);
        private static readonly int[] TvaWorkSeq = Range(1500, 100);
        private static readonly int[] TimelineCheckQuirk = Range(1600, 150);

        private static int[] Range(int start, int count)
        {
            int[] a = new int[count];
            for (int i = 0; i < count; i++) a[i] = start + i;
            return a;
        }

        private readonly UserControl _mascot;
        private readonly WriteableBitmap _bitmap;
        private readonly DispatcherTimer _timer;
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly PropertyInfo _moodProp;
        private readonly string _frameDir;
        private readonly string _commandPath;
        private readonly Random _random = new Random();

        private int[] _sequence = IdleSeq;
        private double _stepMs = StepMs;
        private int _pos;
        private string _moodKey = "";
        private bool _started;
        private long _animatorStartedMs = -1;

        private long _nextStepMs;
        private long _nextQuirkMs;
        private long _nextGazeAllowedMs;
        private long _workingSinceMs;

        private bool _quirkActive;
        private bool _quirkIsSkit;
        private int[] _quirkSequence;
        private int _quirkPos;

        private bool _wavePending;
        private bool _tadaPending;
        private int _jealousLevel;
        private bool _jealousPending;
        private long _speakUntilMs;
        private long _listenUntilMs;

        private long _lastCommandCheckMs;
        private long _lastWindowScanMs;
        private long _lastTadaMs = -100000;
        private IntPtr _lastForeground;
        private readonly HashSet<long> _seenWindows = new HashSet<long>();
        private bool _windowBaselineReady;

        private int _currentIndex = -1;

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int index);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        private static long GetIdleMilliseconds()
        {
            try
            {
                LASTINPUTINFO info = new LASTINPUTINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
                if (!GetLastInputInfo(ref info)) return 0;
                uint now = (uint)Environment.TickCount;
                return unchecked(now - info.dwTime);
            }
            catch
            {
                return 0;
            }
        }

        public MascotAnimator(UserControl mascot, WriteableBitmap bitmap)
        {
            _mascot = mascot;
            _bitmap = bitmap;
            _moodProp = mascot.GetType().GetProperty("Mood");
            string petDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MissMinutePet");
            _frameDir = Path.Combine(petDir, "frames_new");
            _commandPath = Path.Combine(petDir, "pet_command.txt");

            _clock.Start();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(12) };
            _timer.Tick += OnTick;

            _mascot.Loaded += OnLoaded;
            _mascot.Unloaded += OnUnloaded;
            _mascot.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
        }

        public void Start()
        {
            if (_started) return;
            _started = true;
            _animatorStartedMs = NowMs();
            _moodKey = "";
            EnterCurrentMood();
            _timer.Start();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Diag("animator loaded");
            if (_started && !_timer.IsEnabled) _timer.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            Diag("animator unloaded");
            _timer.Stop();
            _started = false;
        }

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            _wavePending = true;
        }

        private static void Diag(string message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MascotPatch.LogPath));
                File.AppendAllText(MascotPatch.LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
            }
            catch { }
        }

        private string GetMood()
        {
            try
            {
                object value = _moodProp?.GetValue(_mascot);
                return value?.ToString() ?? "Idle";
            }
            catch
            {
                return "Idle";
            }
        }

        private double RandomWaitMs()
        {
            if (GetIdleMilliseconds() >= 12000) return _random.Next(4200, 7800);
            return _random.Next(5600, 10500);
        }

        private long NowMs()
        {
            return (long)_clock.Elapsed.TotalMilliseconds;
        }

        // ------------------------------------------------------------------
        // command file from the watcher (jealousy triggers, test commands)
        // ------------------------------------------------------------------
        private void UpdateCommands(long now)
        {
            if (now - _lastCommandCheckMs < 400) return;
            _lastCommandCheckMs = now;
            try
            {
                if (!File.Exists(_commandPath)) return;
                string raw = "";
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    try
                    {
                        raw = File.ReadAllText(_commandPath).Trim();
                        break;
                    }
                    catch (IOException)
                    {
                        System.Threading.Thread.Sleep(15);
                    }
                }
                try { File.Delete(_commandPath); } catch { }
                if (string.IsNullOrEmpty(raw)) return;

                string[] parts = raw.Split(':');
                string cmd = parts[0].Trim().ToLowerInvariant();
                if (cmd == "jealous")
                {
                    int level = 2;
                    if (parts.Length > 2) int.TryParse(parts[2].Trim(), out level);
                    _jealousLevel = Math.Max(1, Math.Min(4, level));
                    _jealousPending = true;
                    _wavePending = false;
                    Diag("command: jealous level " + _jealousLevel);
                }
                else if (cmd == "gaze")
                {
                    _jealousPending = false;
                    StartQuirk(GazeFollowQuirk, now);
                }
                else if (cmd == "timeline")
                {
                    StartQuirk(TimelineCheckQuirk, now);
                    Diag("command: timeline check");
                }
                else if (cmd == "tva")
                {
                    StartQuirk(TvaWorkSeq, now);
                    Diag("command: tva work");
                }
                else if (cmd == "wave")
                {
                    _wavePending = true;
                }
                else if (cmd == "tada")
                {
                    _tadaPending = true;
                }
                else if (cmd == "tea")
                {
                    _tadaPending = false;
                    StartQuirk(TeaQuirk, now);
                }
                else if (cmd == "speak")
                {
                    int durationMs = 3500;
                    if (parts.Length > 1) int.TryParse(parts[1].Trim(), out durationMs);
                    _speakUntilMs = now + Math.Max(900, Math.Min(15000, durationMs));
                    _listenUntilMs = 0;
                    CancelQuirk();
                }
                else if (cmd == "listen")
                {
                    _listenUntilMs = now + 2200;
                    _speakUntilMs = 0;
                    CancelQuirk();
                }
                else if (cmd == "giggle")
                {
                    StartQuirk(GiggleQuirk, now);
                }
                else if (cmd == "snoop")
                {
                    StartQuirk(SnoopQuirk, now);
                }
                else if (cmd == "sideeye")
                {
                    StartQuirk(SideEyeQuirk, now);
                }
                else if (cmd == "sweetdark")
                {
                    StartQuirk(SweetDarkQuirk, now);
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // new app window detection (plays the "ta-da" reaction)
        // ------------------------------------------------------------------
        private static readonly HashSet<string> IgnoredProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp",
            "LockApp", "TextInputHost", "OpenClaw.Tray.WinUI", "MissMinuteHeal",
            "WindowsInternal.ComposableShell.Experiences.TextInput.InputApp"
        };

        private void UpdateNewAppWatch(long now)
        {
            if (now - _lastWindowScanMs < 250) return;
            _lastWindowScanMs = now;

            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == _lastForeground) return;
                _lastForeground = fg;

                long key = fg.ToInt64();
                if (_seenWindows.Contains(key)) return;
                if (_seenWindows.Count > 400) _seenWindows.Clear();
                _seenWindows.Add(key);

                // First window after start is the baseline. Stay quiet while the tray starts up.
                if (!_windowBaselineReady || _animatorStartedMs < 0 || now - _animatorStartedMs < 4000)
                {
                    _windowBaselineReady = true;
                    return;
                }

                // Only real app windows: visible, titled, unowned, not a tool window.
                if (!IsWindowVisible(fg)) return;
                if (GetWindowTextLength(fg) == 0) return;
                if (GetWindow(fg, 4 /* GW_OWNER */) != IntPtr.Zero) return;
                int exStyle = GetWindowLong(fg, -20 /* GWL_EXSTYLE */);
                if ((exStyle & 0x00000080 /* WS_EX_TOOLWINDOW */) != 0) return;

                string process = GetWindowProcessName(fg);
                if (string.IsNullOrEmpty(process) || IgnoredProcesses.Contains(process)) return;

                if (now - _lastTadaMs < 6000) return;
                _lastTadaMs = now;
                _tadaPending = true;
                Diag("new app window: " + process);
            }
            catch { }
        }

        private static string GetWindowProcessName(IntPtr hwnd)
        {
            uint pid = 0;
            GetWindowThreadProcessId(hwnd, out pid);
            // UWP / packaged apps sit inside an ApplicationFrameHost frame: use the hosted app process.
            if (pid != 0)
            {
                try
                {
                    string first = Process.GetProcessById((int)pid).ProcessName;
                    if (string.Equals(first, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                    {
                        uint childPid = 0;
                        uint framePid = pid;
                        EnumChildWindows(hwnd, (child, lparam) =>
                        {
                            uint cpid = 0;
                            GetWindowThreadProcessId(child, out cpid);
                            if (cpid != 0 && cpid != framePid)
                            {
                                childPid = cpid;
                                return false;
                            }
                            return true;
                        }, IntPtr.Zero);
                        if (childPid != 0) pid = childPid;
                    }
                }
                catch { }
            }
            if (pid == 0) return null;
            try
            {
                return Process.GetProcessById((int)pid).ProcessName;
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------
        // main loop
        // ------------------------------------------------------------------
        private void OnTick(object sender, object e)
        {
            long now = NowMs();
            string mood = GetMood();

            UpdateCommands(now);
            UpdateNewAppWatch(now);

            // Brief, event-driven face acting rides over the app's broad mood while a
            // person is speaking or Miss Minutes is voicing a reply.
            int[] eventSequence = _speakUntilMs > now ? SpeakingSeq :
                (_listenUntilMs > now ? ListeningSeq : null);
            if (eventSequence != null)
            {
                string eventKey = eventSequence == SpeakingSeq ? "event:speak" : "event:listen";
                if (_moodKey != eventKey)
                {
                    CancelQuirk();
                    _moodKey = eventKey;
                    _sequence = eventSequence;
                    _stepMs = StepMs;
                    _pos = 0;
                    ShowFrame(_sequence[0]);
                    _nextStepMs = now + (long)_stepMs;
                    return;
                }
                StepIfDue(now, false);
                return;
            }
            if (_moodKey.StartsWith("event:", StringComparison.Ordinal)) _moodKey = "";

            // A sustained Working mood gets the dedicated TVA terminal animation;
            // brief work pulses keep the original small working pose.
            if (mood == "Working")
            {
                if (_workingSinceMs == 0) _workingSinceMs = now;
            }
            else
            {
                _workingSinceMs = 0;
            }

            // Real OpenClaw moods always win over idle quirks.
            if (mood != "Idle")
            {
                CancelQuirk();
                _wavePending = false;
                _tadaPending = false;
                _jealousPending = false;
                string key = "mood:" + mood;
                if (key != _moodKey)
                {
                    _moodKey = key;
                    SetMoodSequence(mood);
                    _pos = 0;
                    ShowFrame(_sequence[0]);
                    _nextStepMs = now + (long)_stepMs;
                    return;
                }
                if (mood == "Working" && _workingSinceMs > 0 && now - _workingSinceMs >= 12000 && _sequence != TvaWorkSeq)
                {
                    _sequence = TvaWorkSeq;
                    _stepMs = StepMs;
                    _pos = 0;
                    ShowFrame(_sequence[0]);
                    _nextStepMs = now + (long)_stepMs;
                    return;
                }
                StepIfDue(now, false);
                return;
            }

            // Return to the idle loop.
            if (_moodKey != "mood:Idle")
            {
                _moodKey = "mood:Idle";
                CancelQuirk();
                _sequence = IdleSeq;
                _stepMs = StepMs;
                _pos = 0;
                ShowFrame(_sequence[0]);
                _nextStepMs = now + (long)_stepMs;
                _nextQuirkMs = now + (long)RandomWaitMs();
                return;
            }

            if (_quirkActive)
            {
                if (_quirkIsSkit && GetIdleMilliseconds() < 2000)
                {
                    // The user came back; stop the private skit and act innocent.
                    CancelQuirk();
                    _sequence = IdleSeq;
                    _stepMs = StepMs;
                    _pos = 0;
                    ShowFrame(_sequence[0]);
                    _nextStepMs = now + (long)_stepMs;
                    _nextQuirkMs = now + (long)RandomWaitMs();
                    return;
                }
                StepIfDue(now, true);
                return;
            }

            if (_jealousPending)
            {
                _jealousPending = false;
                StartQuirk(JealousQuirk, now);
                _nextQuirkMs = now + (long)RandomWaitMs();
                return;
            }

            if (_wavePending)
            {
                _wavePending = false;
                StartQuirk(WaveQuirk, now);
                _nextQuirkMs = now + (long)RandomWaitMs();
                return;
            }

            if (_tadaPending)
            {
                _tadaPending = false;
                StartQuirk(TadaQuirk, now);
                _nextQuirkMs = now + (long)RandomWaitMs();
                return;
            }

            if (now >= _nextQuirkMs)
            {
                _nextQuirkMs = now + (long)RandomWaitMs();
                bool mouseIdle = GetIdleMilliseconds() >= 12000;
                bool prolongedIdle = GetIdleMilliseconds() >= 60000;
                int roll = _random.Next(100);

                if (mouseIdle)
                {
                    if (prolongedIdle && roll >= 91) StartQuirk(TimelineCheckQuirk, now);
                    else if (roll < 22) StartQuirk(TeaQuirk, now);
                    else if (roll < 41) StartQuirk(SnoopQuirk, now);
                    else if (roll < 55) StartQuirk(SweetDarkQuirk, now);
                    else if (roll < 68) StartQuirk(SideEyeQuirk, now);
                    else if (roll < 81) StartQuirk(GiggleQuirk, now);
                    else StartQuirk(WaveQuirk, now);
                }
                else
                {
                    // Eye-follow is a rare treat: at most once every 80-160 seconds, and only
                    // on some of the idle slots, so it never feels overused.
                    bool canGaze = now >= _nextGazeAllowedMs;
                    if (canGaze && roll < 38)
                    {
                        StartQuirk(GazeFollowQuirk, now);
                        _nextGazeAllowedMs = now + _random.Next(80000, 160000);
                    }
                    else if (roll < 58) StartQuirk(SideEyeQuirk, now);
                    else if (roll < 72) StartQuirk(GiggleQuirk, now);
                    else if (roll < 83) StartQuirk(WaveQuirk, now);
                    else if (roll < 91) StartQuirk(SweetDarkQuirk, now);
                    else if (roll < 96) StartQuirk(TadaQuirk, now);
                    else StartQuirk(TeaQuirk, now);
                }
                return;
            }

            StepIfDue(now, false);
        }

        private void EnterCurrentMood()
        {
            long now = NowMs();
            string mood = GetMood();
            if (mood == "Idle")
            {
                _moodKey = "mood:Idle";
                _sequence = IdleSeq;
                _stepMs = StepMs;
                _pos = 0;
                ShowFrame(_sequence[0]);
                _nextStepMs = now + (long)_stepMs;
                _nextQuirkMs = now + (long)RandomWaitMs();
                _nextGazeAllowedMs = now + _random.Next(60000, 120000);
            }
            else
            {
                _moodKey = "mood:" + mood;
                SetMoodSequence(mood);
                _pos = 0;
                ShowFrame(_sequence[0]);
                _nextStepMs = now + (long)_stepMs;
            }
        }

        private void SetMoodSequence(string mood)
        {
            switch (mood)
            {
                case "Working":
                    _sequence = WorkingSeq;
                    _stepMs = StepMs;
                    break;
                case "Curious":
                case "Thinking":
                    _sequence = ThinkingSeq;
                    _stepMs = StepMs;
                    break;
                case "Happy":
                case "Celebrating":
                    _sequence = HappySeq;
                    _stepMs = StepMs;
                    break;
                case "Sad":
                    // Errors in OpenClaw arrive as "Sad"; show the fuming red-eye fit instead.
                    _sequence = ErrorSeq;
                    _stepMs = StepMs;
                    break;
                case "Attentive":
                    // Warnings get the suspicious side-eye.
                    _sequence = WarningSeq;
                    _stepMs = StepMs;
                    break;
                case "Listening":
                case "Conversation":
                    _sequence = ListeningSeq;
                    _stepMs = StepMs;
                    break;
                case "Speaking":
                case "Talking":
                    _sequence = SpeakingSeq;
                    _stepMs = StepMs;
                    break;
                case "Sleepy":
                    _sequence = SleepySeq;
                    _stepMs = 500;
                    break;
                default:
                    _sequence = IdleSeq;
                    _stepMs = StepMs;
                    break;
            }
        }

        private void StepIfDue(long now, bool quirk)
        {
            if (now < _nextStepMs) return;

            _nextStepMs += (long)_stepMs;
            if (_nextStepMs < now - 80) _nextStepMs = now + (long)_stepMs;

            if (quirk)
            {
                AdvanceQuirk();
            }
            else
            {
                _pos++;
                if (_pos >= _sequence.Length) _pos = 0;
                ShowFrame(_sequence[_pos]);
            }
        }

        private void CancelQuirk()
        {
            _quirkActive = false;
            _quirkIsSkit = false;
            _quirkSequence = null;
            _quirkPos = 0;
        }

        private void StartQuirk(int[] sequence, long now)
        {
            _quirkActive = true;
            _quirkIsSkit = sequence == TeaQuirk || sequence == SnoopQuirk ||
                sequence == TimelineCheckQuirk || sequence == TvaWorkSeq;
            _quirkSequence = sequence;
            _quirkPos = 0;
            _stepMs = StepMs;
            ShowFrame(sequence[0]);
            _nextStepMs = now + (long)_stepMs;
        }

        private void AdvanceQuirk()
        {
            _quirkPos++;
            if (_quirkPos >= _quirkSequence.Length)
            {
                long now = NowMs();
                if (_quirkSequence == SpeakingSeq && now < _speakUntilMs)
                {
                    _quirkPos = 0;
                    ShowFrame(_quirkSequence[0]);
                    _nextStepMs = now + (long)_stepMs;
                    return;
                }
                CancelQuirk();
                _sequence = IdleSeq;
                _stepMs = StepMs;
                _pos = 0;
                ShowFrame(_sequence[0]);
                _nextStepMs = now + (long)_stepMs;
                return;
            }
            ShowFrame(_quirkSequence[_quirkPos]);
        }

        // Copies the frame straight into the one bitmap. No source swaps, no fades.
        private void ShowFrame(int index)
        {
            try
            {
                if (index == _currentIndex) return;
                string path = Path.Combine(_frameDir, "f_" + index.ToString("000") + ".bin");
                if (!File.Exists(path)) return;
                byte[] data = File.ReadAllBytes(path);
                if (data.Length != FrameBytes) return;
                using (Stream s = _bitmap.PixelBuffer.AsStream())
                {
                    s.Write(data, 0, FrameBytes);
                }
                _bitmap.Invalidate();
                _currentIndex = index;
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(MascotPatch.LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " frame " + index + " failed: " + ex.Message + Environment.NewLine);
                }
                catch { }
            }
        }
    }
}
