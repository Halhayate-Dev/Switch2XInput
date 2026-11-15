using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Switch2XInput
{
    internal sealed class BridgeSnapshot
    {
        internal readonly string Status, Calibration;
        internal readonly bool Connected;
        internal readonly GamepadReport Report;
        internal readonly long Reports;
        internal readonly byte BackButtons;
        internal BridgeSnapshot(string status, bool connected, GamepadReport report, long reports, string calibration, byte backButtons = 0)
        { Status = status; Connected = connected; Report = report; Reports = reports; Calibration = calibration; BackButtons = backButtons; }
    }

    internal static class SessionLoop
    {
        internal static void Run(IInputDevice input, IXboxOutput output, AppSettings settings, CancellationToken token,
            Action<GamepadReport, byte> received, Func<long> milliseconds, KeyboardState keyboard = null)
        {
            long lastInput = milliseconds();
            var mapping = new BackButtonMapper(settings, keyboard ?? new KeyboardState(new WindowsKeyboardSender()));
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    byte[] data = input.Read(20);
                    token.ThrowIfCancellationRequested();
                    long now = milliseconds();
                    GamepadReport report;
                    if (Protocol.TryDecode(data, input.Calibration, settings.MatchLabels, settings.DeadzonePercent, out report))
                    {
                        lastInput = now;
                        mapping.Apply(data, ref report);
                        output.Attach(); output.Update(report); received(report, BackButtonMapper.PhysicalButtons(data));
                    }
                    if (now - lastInput > 250) throw new IOException(L.T("status.inputStale"));
                }
            }
            finally { try { mapping.ReleaseAll(); } finally { output.Detach(); } }
        }
    }

    internal sealed class BridgeService : IDisposable
    {
        private CancellationTokenSource cancellation;
        private Task worker;
        private long reports;
        private readonly KeyboardState keyboard = new KeyboardState(new WindowsKeyboardSender());
        private volatile BridgeSnapshot snapshot = new BridgeSnapshot(L.T("status.stopped"), false, new GamepadReport(), 0, "");
        internal void RefreshLanguage() { if(!Running) SetStatus(L.T("status.stopped")); }
        internal BridgeSnapshot Snapshot { get { return snapshot; } }
        internal bool Running { get { return worker != null && !worker.IsCompleted; } }
        internal void Start(AppSettings settings)
        {
            if (Running) return;
            settings.Validate();
            if (cancellation != null) cancellation.Dispose();
            cancellation = new CancellationTokenSource();
            CancellationToken token = cancellation.Token;
            AppSettings options = settings.Copy();
            SetStatus(L.T("status.connecting"));
            worker = Task.Factory.StartNew(delegate { Work(options, token); }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        internal async Task StopAsync()
        {
            Task current = worker;
            if (current == null) return;
            SetStatus(L.T("status.stopping"));
            cancellation.Cancel();
            await current.ConfigureAwait(false);
            if (keyboard.HasHeldKeys) throw new IOException(L.T("error.keyRelease"));
        }
        private void SetStatus(string status)
        {
            if (snapshot.Status != status) AppLog.Write(status);
            snapshot = new BridgeSnapshot(status, false, new GamepadReport(), Interlocked.Read(ref reports), "");
        }
        private void Work(AppSettings settings, CancellationToken token)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        keyboard.ReleaseAll();
                        using (var output = new XboxOutput())
                        using (var input = new UsbController(token))
                        {
                            SetStatus(L.T("status.waitingInput"));
                            long lastDisplay = -100;
                            SessionLoop.Run(input, output, settings, token, delegate(GamepadReport report, byte backButtons)
                            {
                                long total = Interlocked.Increment(ref reports);
                                if (clock.ElapsedMilliseconds - lastDisplay >= 100)
                                {
                                    if (!snapshot.Connected) AppLog.Write(L.T("log.usbStarted") + input.CalibrationSource);
                                    snapshot = new BridgeSnapshot(L.T("status.converting"), true, report, total, input.CalibrationSource, backButtons);
                                    lastDisplay = clock.ElapsedMilliseconds;
                                }
                            }, delegate { return clock.ElapsedMilliseconds; }, keyboard);
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception error)
                    {
                        SetStatus(error.Message);
                        if (token.WaitHandle.WaitOne(1000)) break;
                    }
                }
            }
            finally
            {
                try { keyboard.ReleaseAll(); SetStatus(L.T("status.stopped")); }
                catch (Exception error) { SetStatus(error.Message); }
            }
        }
        public void Dispose()
        {
            if (cancellation != null) cancellation.Cancel();
            if (worker != null) worker.GetAwaiter().GetResult();
            try { keyboard.ReleaseAll(); } catch (Exception error) { AppLog.Write(error.Message); }
            if (cancellation != null) { cancellation.Dispose(); cancellation = null; }
        }
    }
}
