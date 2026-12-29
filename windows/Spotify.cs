using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

static partial class SystemVolume
{
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionManager
    {
        void GetAudioSessionControl(); void GetSimpleAudioVolume();
        void GetSessionEnumerator(out ISessions sessions);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IControl
    {
        void GetState(out int state);
        void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath();
        void GetGroupingParam(); void SetGroupingParam(); void Register(); void Unregister();
        void GetSessionIdentifier(); void GetSessionInstanceIdentifier();
        void GetProcessId(out int pid);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMeter { void GetPeakValue(out float peak); }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionVolume
    {
        void SetVolume(); void GetMasterVolume(out float volume);
        void SetMute(); void GetMute(out bool muted);
    }

    // Keep Core Audio enumeration and metering off the cursor thread. No audio samples are captured.
    internal sealed class Spotify : IDisposable
    {
        readonly List<object> sources = new List<object>();
        volatile bool stop;
        public volatile bool paused;
        public volatile float peak;
        public volatile int matches;
        // The player slider is independent of the Windows output volume.
        public volatile float slider = -1;

        static RangeValuePattern FindSlider()
        {
            foreach (var app in Process.GetProcessesByName("Spotify")) using (app)
            {
                if (app.MainWindowHandle == IntPtr.Zero) continue;
                var root = AutomationElement.FromHandle(app.MainWindowHandle);
                var sliders = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider));
                foreach (AutomationElement item in sliders)
                {
                    var name = (item.Current.Name ?? "").ToLowerInvariant();
                    if (!name.Contains("volume") && !name.Contains("громк") && !name.Contains("lautstärke") &&
                        !name.Contains("volumen") && !name.Contains("音量")) continue;
                    if (item.TryGetCurrentPattern(RangeValuePattern.Pattern, out object pattern))
                        return (RangeValuePattern)pattern;
                }
            }
            return null;
        }

        void ReadSlider()
        {
            RangeValuePattern control = null;
            while (!stop)
            {
                try
                {
                    if (paused) { control = null; slider = -1; Thread.Sleep(150); continue; }
                    if (matches == 0) { control = null; slider = -1; }
                    else
                    {
                        control = control ?? FindSlider();
                        if (control != null)
                        {
                            var v = control.Current;
                            slider = v.Maximum > v.Minimum ? (float)((v.Value - v.Minimum) / (v.Maximum - v.Minimum)) : -1;
                        }
                    }
                }
                catch (Exception)
                {
                    // Spotify can recreate its player or close while the UIA request is in flight.
                    control = null; slider = -1;
                }
                Thread.Sleep(control == null ? 1800 : 400);
            }
        }

        public Spotify(bool paused = false)
        {
            this.paused = paused;
            var worker = new Thread(Poll) { IsBackground = true, Name = "Spotify meter" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            new Thread(ReadSlider) { IsBackground = true, Name = "Spotify volume" }.Start();
        }

        public void Dispose() => stop = true;

        void Clear()
        {
            foreach (var source in sources) Marshal.ReleaseComObject(source);
            sources.Clear();
        }

        void Discover()
        {
            Clear();
            var devices = (IEnumerator)new Enumerator();
            IDevice device = null; object manager = null; ISessions sessions = null;
            try
            {
                if (devices.GetDefaultAudioEndpoint(0, 1, out device) != 0) return;
                var id = typeof(ISessionManager).GUID;
                if (device.Activate(ref id, 23, IntPtr.Zero, out manager) != 0) return;
                ((ISessionManager)manager).GetSessionEnumerator(out sessions);
                sessions.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    object session = null;
                    try
                    {
                        sessions.GetSession(i, out session);
                        if (!(session is IControl control)) continue;
                        control.GetProcessId(out int pid);
                        if (pid <= 0) continue;
                        using (var app = Process.GetProcessById(pid))
                            if (!app.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!(session is IMeter) || !(session is ISessionVolume)) continue;
                        sources.Add(session); session = null;
                    }
                    catch (Exception e) when (e is ArgumentException || e is InvalidOperationException ||
                        e is System.ComponentModel.Win32Exception || e is COMException) { }
                    finally { if (session != null) Marshal.ReleaseComObject(session); }
                }
            }
            finally
            {
                matches = sources.Count;
                if (sessions != null) Marshal.ReleaseComObject(sessions);
                if (manager != null) Marshal.ReleaseComObject(manager);
                if (device != null) Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(devices);
            }
        }

        void Poll()
        {
            var refresh = new Stopwatch();
            try
            {
                while (!stop)
                {
                    try
                    {
                        if (paused) { peak = 0; Clear(); refresh.Reset(); Thread.Sleep(150); continue; }
                        if (!refresh.IsRunning || refresh.ElapsedMilliseconds > 1800) { Discover(); refresh.Restart(); }
                        float level = 0;
                        foreach (var source in sources)
                        {
                            ((IControl)source).GetState(out int state);
                            if (state != 1) continue;
                            var mixer = (ISessionVolume)source;
                            mixer.GetMute(out bool muted);
                            if (muted) continue;
                            mixer.GetMasterVolume(out float gain);
                            ((IMeter)source).GetPeakValue(out float value);
                            level = Math.Max(level, value * gain);
                        }
                        peak = level;
                        Thread.Sleep(sources.Count == 0 ? 400 : 25);
                    }
                    catch (Exception e) when (e is COMException || e is InvalidCastException || e is InvalidOperationException)
                    {
                        peak = 0; refresh.Reset(); Thread.Sleep(1000);
                    }
                }
            }
            finally { Clear(); }
        }
    }
}
