using System.Runtime.InteropServices;

namespace BackloggdLogger;

static partial class Theme
{
    // Frames paced by the compositor instead of a 15 ms WinForms timer (which beats against 60/144 Hz):
    // a background thread waits on DwmFlush (one composition pass) and posts frame() to the owner's UI
    // thread. frame() returns true while something still moves; returning false stops the pump. At most
    // one frame is queued at a time, so a busy UI thread drops frames instead of piling them up.
    // Time each animation with a Stopwatch; frames only say when to paint.
    public sealed class FramePump : IDisposable
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmFlush();

        readonly Control _owner;
        readonly Func<bool> _frame;
        readonly object _gate = new();
        Thread? _thread;
        volatile bool _running;
        volatile bool _slow;
        int _queued;

        public FramePump(Control owner, Func<bool> frame)
        {
            _owner = owner;
            _frame = frame;
        }

        public bool Running => _running;

        // About 30 frames a second instead of the screen's rate, for a line that moves less than a pixel per frame.
        // Start goes back to the full rate at once.
        public bool Slow { get => _slow; set => _slow = value; }

        const int SlowWaitMs = 20;

        // Starts the pump, or keeps it going when it already runs. Call on the UI thread.
        public void Start()
        {
            lock (_gate)
            {
                _running = true;
                _slow = false;
                Monitor.Pulse(_gate);
                if (_thread is not null) return;
                _thread = new Thread(Loop) { IsBackground = true, Name = "FramePump" };
                _thread.Start();
            }
        }

        public void Stop() => _running = false;

        public void Dispose() => Stop();

        void Loop()
        {
            while (true)
            {
                lock (_gate)
                {
                    if (!_running || _owner.IsDisposed) { _running = false; _thread = null; return; }
                    if (_slow) Monitor.Wait(_gate, SlowWaitMs);
                }
                bool flushed;
                try { flushed = DwmFlush() == 0; }
                catch (Exception) { flushed = false; }
                if (!flushed) Thread.Sleep(15);
                if (!_running || Interlocked.CompareExchange(ref _queued, 1, 0) != 0) continue;
                try
                {
                    if (!_owner.IsHandleCreated) { Interlocked.Exchange(ref _queued, 0); _running = false; continue; }
                    _owner.BeginInvoke(Tick);
                }
                catch (Exception)
                {
                    // The handle went away between the check and the post.
                    Interlocked.Exchange(ref _queued, 0);
                    _running = false;
                }
            }
        }

        void Tick()
        {
            Interlocked.Exchange(ref _queued, 0);
            if (!_running) return;
            if (!_frame()) _running = false;
        }
    }
}
